"""What the agent can know about a building, and the causes it can choose from."""

from dataclasses import dataclass, field
from typing import Any, Protocol

MAX_AIRFLOW = 300  # L/s of a room controller with a fully open damper.

CAUSES = {
    "damper_stuck": "The damper does not move: the command is high, but little air arrives.",
    "reheat_valve_leaking": "The hot water valve does not close: the air is warmed although the reheat command is 0.",
    "sensor_fault": "The temperature sensor is broken: the reading never changes at all.",
    "supply_air_warm": "The central air handling unit delivers warm air. Every zone of the building feels it.",
    "heat_load_too_high": "People or equipment give off more heat than full cooling can remove. All equipment works.",
    "setpoint_out_of_reach": "The cooling setpoint was set lower than the system can reach. All equipment works.",
    "planned_work": "An open work order announces work that explains the alarm. Nobody has to do anything more.",
}


@dataclass(frozen=True)
class Alarm:
    """A comfort alarm and the zone it belongs to."""

    id: int
    zone_id: int
    zone_name: str
    site_id: int
    kind: str
    detail: str
    raised_at: str


class Building(Protocol):
    """Read-only access to the platform. The agent has nothing else."""

    def history(self, zone_id: int, hours: float) -> list[dict[str, Any]]:
        """Return readings, oldest first."""

    def zones(self, site_id: int) -> list[dict[str, Any]]:
        """Return the current state of every zone of a site."""

    def setpoint_changes(self, zone_id: int) -> list[dict[str, Any]]:
        """Return who changed the setpoints, when and why, newest first."""

    def work_orders(self, zone_id: int) -> list[dict[str, Any]]:
        """Return maintenance work on the zone, newest first."""


@dataclass
class Proposal:
    """Something a person can approve with one click."""

    action: str
    reason: str
    cool_setpoint: float | None = None
    heat_setpoint: float | None = None


@dataclass
class Finding:
    """The result of an investigation."""

    cause: str
    confidence: float
    summary: str
    evidence: list[str] = field(default_factory=list)
    proposal: Proposal | None = None
    source: str = "model"
