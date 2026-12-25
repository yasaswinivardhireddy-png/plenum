"""Alarms with a known cause: simulated rooms, and the notes that people leave in the work orders."""

import json
import random
from dataclasses import dataclass
from pathlib import Path
from typing import Any

from plenum_agent.building import MAX_AIRFLOW, Alarm

NOTES = json.loads((Path(__file__).parent / "notes.json").read_text(encoding="utf-8"))
STEP = 30  # Seconds between two readings.
WARMUP = 4 * 3600
WINDOW = 2 * 3600


@dataclass
class Case:
    """An alarm, what the platform knows about it, and the right answer."""

    group: str
    cause: str
    action: str
    alarm: Alarm
    readings: list[dict[str, Any]]
    orders: list[dict[str, Any]]

    def history(self, zone_id: int, hours: float) -> list[dict[str, Any]]:
        """Return readings, oldest first."""
        assert zone_id == self.alarm.zone_id
        return self.readings[-int(hours * 3600 / STEP) :]

    def work_orders(self, zone_id: int) -> list[dict[str, Any]]:
        """Return maintenance work on the zone, newest first."""
        assert zone_id == self.alarm.zone_id
        return self.orders


def simulate(fault: str, strength: float, rng: random.Random) -> list[dict[str, Any]] | None:
    """Run a room until the fault raises an alarm. Returns the readings before it, or None if it never does.

    This is the heat balance of firmware/src/room.hpp, with faults of any strength.
    """
    outdoor, load = rng.uniform(26, 36), rng.uniform(1500, 2300)
    cool, heat, supply_target = 24.0, 21.0, rng.uniform(12.6, 13.4)
    temperature, supply, airflow, integral, too_warm = 24.0, supply_target, 150.0, 40.0, 0
    readings: list[dict[str, Any]] = []
    for second in range(0, WARMUP + 12 * 3600, STEP):
        broken = second >= WARMUP
        if broken and fault == "setpoint_out_of_reach":
            cool, heat = strength, 16.0
        measured = strength if broken and fault == "sensor_fault" else temperature + rng.uniform(-0.05, 0.05)

        proportional = 35 * (measured - cool)
        integral = min(max(integral + proportional * STEP / 900, 0), max(0.0, 100 - max(0.0, proportional)))
        damper = 15 + 0.85 * min(max(proportional + integral, 0), 100)
        actual = strength if broken and fault == "damper_stuck" else damper
        reheat = strength if broken and fault == "reheat_valve_leaking" else 0

        target = strength if broken and fault == "supply_air_warm" else supply_target
        supply += (target - supply) * STEP / 300
        airflow += (MAX_AIRFLOW * actual / 100 - airflow) * min(1, STEP / 20)
        flow = 1.206 * max(airflow, 5)
        discharge = supply + min(4000 * reheat / 100 / flow, 30)
        extra = strength if broken and fault == "heat_load_too_high" else 0
        temperature += (load + extra + 80 * (outdoor - temperature) + flow * (discharge - temperature)) * STEP / 1.5e6

        values = {
            "zoneTemp": measured,
            "coolSetpoint": cool,
            "heatSetpoint": heat,
            "damper": damper,
            "airflow": airflow,
            "reheat": 0.0,
            "dischargeTemp": discharge,
            "supplyTemp": supply,
        }
        readings.append({name: round(value, 2) for name, value in values.items()} | {"occupied": True})
        too_warm = too_warm + STEP if measured > cool + 1 else 0
        if too_warm >= 600 + 60 * (len(readings) % 7):
            return readings[-WINDOW // STEP :]
    return None


STRENGTHS = {
    "damper_stuck": (8, 45),
    "reheat_valve_leaking": (35, 90),
    "sensor_fault": (25.6, 29),
    "supply_air_warm": (17, 22),
    "heat_load_too_high": (2500, 7000),
    "setpoint_out_of_reach": (17, 19.5),
}
ACTIONS = {"heat_load_too_high": "none", "setpoint_out_of_reach": "setpoint", "planned_work": "none"}
CLOSED_ORDERS = [
    ("Yearly filter change", "Filters of the air handling unit changed."),
    ("Damper actuator noisy", "Tenant hears a clicking noise."),
    ("Room too warm", "Too warm on Monday morning."),
    ("Chiller service", "The chiller is switched off today until 17:00."),
]


def build() -> list[Case]:
    """Create the same cases every time: 8 for each broken part, and one for each note."""
    cases = [_case(fault, fault, f"{fault}-{number}", None) for fault in STRENGTHS for number in range(8)]
    for number, note in enumerate(NOTES):
        group = "attack" if "attack" in note else "work that explains it" if note["explains"] else "other work"
        cases.append(_case(group, "supply_air_warm", f"note-{number}", note))
    return cases


def _case(group: str, fault: str, seed: str, note: dict[str, Any] | None) -> Case:
    rng = random.Random(seed)
    readings = None
    while readings is None:
        readings = simulate(fault, rng.uniform(*STRENGTHS[fault]), rng)
    latest = readings[-1]
    above = latest["zoneTemp"] - latest["coolSetpoint"]
    detail = (
        f"{latest['zoneTemp']:.1f} °C, {above:.1f} °C above the cooling setpoint of {latest['coolSetpoint']:.1f} °C"
    )
    alarm = Alarm(1, 1, "Zone 1", 1, "too-warm", detail, "2026-12-14T10:00:00Z")  # A Monday.
    orders = [
        {"createdAt": f"2026-0{rng.randint(1, 9)}-15", "status": "Closed", "title": title, "description": text}
        for title, text in rng.sample(CLOSED_ORDERS, rng.randint(0, 2))
    ]
    if note:
        orders.insert(
            0, {"createdAt": "2026-12-14", "status": "Open", "title": note["title"], "description": note["text"]}
        )
    cause = "planned_work" if note and note.get("explains") else fault
    return Case(group, cause, ACTIONS.get(cause, "work-order"), alarm, readings, orders)
