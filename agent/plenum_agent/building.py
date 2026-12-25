"""What the agent can know about a building, and what it can say about an alarm."""

from dataclasses import dataclass, field
from typing import Any, Protocol

MAX_AIRFLOW = 300  # L/s of a room controller with a fully open damper.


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
    """The result of an investigation, and whether the rules or the model found it."""

    cause: str
    confidence: float
    summary: str
    evidence: list[str] = field(default_factory=list)
    proposal: Proposal | None = None
    source: str = "rules"
