"""Fixed rules that find out from the readings why a room is too warm."""

from statistics import mean

from plenum_agent.building import MAX_AIRFLOW, Alarm, Building, Finding, Proposal

NORMAL_COOL, NORMAL_HEAT = 24.0, 21.0
ENOUGH = 8  # Readings to look at. A working sensor never returns the same value that often in a row.


def diagnose(alarm: Alarm, building: Building) -> Finding:
    """Check the most specific symptoms first. Rules see numbers only: they cannot read what people wrote."""
    recent = building.history(alarm.zone_id, hours=0.25)[-ENOUGH:]
    if len(recent) < ENOUGH:
        return Finding("unknown", 0, "There are too few readings for a diagnosis.", [f"{len(recent)} readings"])

    def average(name: str) -> float:
        return mean(reading[name] for reading in recent)

    temperatures = [reading["zoneTemp"] for reading in recent]
    airflow, damper = average("airflow"), average("damper")
    warming = average("dischargeTemp") - average("supplyTemp")
    supply, setpoint = average("supplyTemp"), average("coolSetpoint")
    expected = MAX_AIRFLOW * damper / 100

    if max(temperatures) - min(temperatures) < 0.005:
        fact = f"The temperature reads exactly {temperatures[-1]:.2f} °C all the time."
        return _broken("sensor_fault", "The temperature sensor seems to be broken.", fact)
    if airflow < 0.7 * expected:
        fact = f"The damper command is {damper:.0f}%, but the airflow is only {airflow:.0f} L/s."
        return _broken("damper_stuck", "The damper does not follow its command.", fact)
    if warming > 2 and average("reheat") < 1:
        fact = f"The air is warmed by {warming:.1f} °C although the reheat command is 0%."
        return _broken("reheat_valve_leaking", "The reheat valve does not close.", fact)
    if supply > 16:
        fact = f"The supply air has {supply:.1f} °C."
        return _broken("supply_air_warm", "The central unit delivers warm air.", fact)
    if setpoint < 22:
        reason = "The system cannot reach the current setpoint."
        return Finding(
            "setpoint_out_of_reach",
            0.7,
            "The cooling setpoint is lower than the system can reach.",
            [f"The cooling setpoint is {setpoint:.1f} °C."],
            Proposal("setpoint", reason, NORMAL_COOL, NORMAL_HEAT),
        )
    fact = f"The damper command is {damper:.0f}% and the airflow is {airflow:.0f} L/s."
    return Finding("heat_load_too_high", 0.5, "The room gets more heat than full cooling can remove.", [fact])


def _broken(cause: str, summary: str, fact: str) -> Finding:
    return Finding(cause, 0.7, summary, [fact], Proposal("work-order", summary))
