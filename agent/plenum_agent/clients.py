"""HTTP clients for the platform and for the language model."""

import logging
from datetime import UTC, datetime, timedelta
from typing import Any

import httpx

from plenum_agent.building import Alarm, Finding
from plenum_agent.investigator import ModelError

log = logging.getLogger(__name__)


class PlenumApi:
    """The platform's REST API, signed in as the agent of one customer."""

    def __init__(self, client: httpx.Client, email: str, password: str) -> None:
        """Keep the credentials: the token expires after some hours."""
        self._client, self._credentials = client, {"email": email, "password": password}

    def undiagnosed_alarms(self) -> list[Alarm]:
        """Return the open alarms of rooms that are too warm and that nobody has explained yet, oldest first."""
        items = self._get("/api/v1/alarms", undiagnosed=True)["items"]
        return [
            Alarm(
                item["id"],
                item["zoneId"],
                item["zoneName"],
                item["siteId"],
                item["kind"],
                item["detail"],
                item["raisedAt"],
            )
            for item in reversed(items)
            if item["kind"] == "too-warm"
        ]

    def save(self, alarm: Alarm, finding: Finding) -> None:
        """Attach the finding to the alarm. A proposal then waits for somebody to approve it."""
        proposal = finding.proposal and {
            "action": finding.proposal.action,
            "reason": finding.proposal.reason,
            "coolSetpoint": finding.proposal.cool_setpoint,
            "heatSetpoint": finding.proposal.heat_setpoint,
        }
        body = {
            "cause": finding.cause.replace("_", " ").capitalize(),  # Operators read this as a heading.
            "confidence": finding.confidence,
            "summary": finding.summary,
            "evidence": finding.evidence,
            "proposal": proposal,
        }
        self._send("PUT", f"/api/v1/alarms/{alarm.id}/diagnosis", json=body)

    def history(self, zone_id: int, hours: float) -> list[dict[str, Any]]:
        """Return readings, oldest first."""
        start = (datetime.now(UTC) - timedelta(hours=hours)).isoformat()
        return self._get(f"/api/v1/zones/{zone_id}/telemetry", points=240, **{"from": start})

    def work_orders(self, zone_id: int) -> list[dict[str, Any]]:
        """Return maintenance work on the zone, newest first. While the portal is down, the rules have to do."""
        try:
            return self._get(f"/api/v1/zones/{zone_id}/work-orders")
        except httpx.HTTPStatusError as error:
            if error.response.status_code != httpx.codes.SERVICE_UNAVAILABLE:
                raise
            log.warning("Going on without work orders: %s", error)
            return []

    def _get(self, path: str, **parameters: Any) -> Any:
        return self._send("GET", path, params=parameters).json()

    def _send(self, method: str, path: str, **options: Any) -> httpx.Response:
        response = self._client.request(method, path, **options)
        if response.status_code == httpx.codes.UNAUTHORIZED:
            session = self._client.post("/api/v1/auth/token", json=self._credentials).raise_for_status().json()
            self._client.headers["Authorization"] = f"Bearer {session['token']}"
            response = self._client.request(method, path, **options)
        return response.raise_for_status()


class ChatModel:
    """Any server with an OpenAI-compatible chat API: Azure OpenAI, or llama.cpp on the own machine."""

    def __init__(self, client: httpx.Client, name: str) -> None:
        """Take a client whose base URL ends before /chat/completions."""
        self._client, self._name = client, name

    def ask(self, prompt: str, schema: dict[str, Any]) -> str:
        """Return JSON that follows the schema."""
        body = {
            "model": self._name,
            "messages": [{"role": "user", "content": prompt}],
            "response_format": {"type": "json_schema", "json_schema": {"name": "reading", "schema": schema}},
            "temperature": 0,
            "max_tokens": 300,
        }
        try:
            response = self._client.post("chat/completions", json=body).raise_for_status()
            return response.json()["choices"][0]["message"]["content"]
        except (httpx.HTTPError, LookupError) as error:
            raise ModelError(f"the model does not answer ({error})") from error
