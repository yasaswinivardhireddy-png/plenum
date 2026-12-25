"""HTTP clients for the platform and for the language model."""

from datetime import UTC, datetime, timedelta
from typing import Any

import httpx

from plenum_agent.building import Alarm, Finding
from plenum_agent.investigator import InvestigationError


class PlenumApi:
    """The platform's REST API, signed in as the agent of one customer."""

    def __init__(self, client: httpx.Client, email: str, password: str) -> None:
        """Keep the credentials: the token expires after some hours."""
        self._client, self._credentials = client, {"email": email, "password": password}

    def undiagnosed_alarms(self) -> list[Alarm]:
        """Return open comfort alarms that nobody has explained yet, oldest first."""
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
            if item["kind"] != "offline"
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

    def zones(self, site_id: int) -> list[dict[str, Any]]:
        """Return the current state of every zone of a site."""
        return self._get("/api/v1/zones", siteId=site_id)

    def setpoint_changes(self, zone_id: int) -> list[dict[str, Any]]:
        """Return who changed the setpoints, when and why, newest first."""
        return self._get(f"/api/v1/zones/{zone_id}/setpoints")

    def work_orders(self, zone_id: int) -> list[dict[str, Any]]:
        """Return maintenance work on the zone, newest first."""
        return self._get(f"/api/v1/zones/{zone_id}/work-orders")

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

    def complete(self, messages: list[dict[str, Any]], tools: list[dict[str, Any]]) -> dict[str, Any]:
        """Return the next assistant message."""
        body = {
            "model": self._name,
            "messages": messages,
            "tools": tools,
            "temperature": 0,
            "max_tokens": 1200,
            "chat_template_kwargs": {"enable_thinking": False},
        }
        try:
            response = self._client.post("chat/completions", json=body).raise_for_status()
        except httpx.HTTPError as error:
            raise InvestigationError(f"The model does not answer: {error}") from error
        answer = response.json()["choices"][0]["message"]
        return {
            "role": "assistant",
            "content": answer.get("content") or "",
            "tool_calls": answer.get("tool_calls") or [],
        }
