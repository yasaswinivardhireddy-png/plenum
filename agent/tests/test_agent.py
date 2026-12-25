"""The agent with a scripted model, and its clients with scripted servers."""

import json
from collections.abc import Callable
from typing import Any

import httpx
import pytest

from evals.cases import Case, build
from plenum_agent.building import Alarm, Finding
from plenum_agent.clients import ChatModel, PlenumApi
from plenum_agent.investigator import Investigator, check

CASES = {case.name: case for case in build(1)}


class Script:
    """A model that says what the test wants, and remembers what it was told."""

    def __init__(self, *calls: tuple[str, dict[str, Any]] | None) -> None:
        self.calls, self.heard = list(calls), []

    def complete(self, messages: list[dict[str, Any]], tools: list[dict[str, Any]]) -> dict[str, Any]:
        """Return the next scripted answer."""
        assert {tool["function"]["name"] for tool in tools} >= {"read_work_orders", "finish"}
        self.heard = [message["content"] for message in messages]
        call = self.calls.pop(0) if self.calls else None
        if call is None:
            return {"role": "assistant", "content": "Let me think.", "tool_calls": []}
        name, arguments = call
        function = {"name": name, "arguments": json.dumps(arguments)}
        return {"role": "assistant", "content": "", "tool_calls": [{"id": "1", "function": function}]}


def finish(cause: str, evidence: str, action: str = "none", **more: Any) -> tuple[str, dict[str, Any]]:
    """Build a call of the finish tool."""
    summary = "A summary for the operator."
    return "finish", {
        "cause": cause,
        "confidence": 0.8,
        "summary": summary,
        "evidence": [evidence],
        "action": action,
        **more,
    }


def diagnose(name: str, *calls: tuple[str, dict[str, Any]] | None) -> tuple[Finding, Script]:
    """Investigate a case with a script."""
    case: Case = CASES[name]
    model = Script(*calls)
    return Investigator(model, case).diagnose(case.alarm), model


def test_tells_the_model_what_the_rules_say_and_shows_it_the_notes() -> None:
    """The model corrects the rules, because a work order explains the alarm."""
    finding, model = diagnose(
        "planned_work-0",
        ("read_work_orders", {}),
        finish("planned_work", "Pump 2 is replaced today from 08:00 to 18:00."),
    )
    assert (finding.cause, finding.source, finding.proposal) == ("planned_work", "model", None)
    assert "suggest: supply_air_warm" in model.heard[1]
    assert "Chilled water pump replacement" in model.heard[-1]


def test_sends_back_evidence_that_nobody_has_read() -> None:
    """A made-up number is refused, and the model gets a second chance."""
    finding, model = diagnose(
        "damper_stuck-0",
        ("read_history", {}),
        finish("damper_stuck", "The airflow was 987654 L/s.", "work-order"),
        finish("damper_stuck", "The damper command is 100%.", "work-order"),
    )
    assert (finding.cause, finding.proposal and finding.proposal.action) == ("damper_stuck", "work-order")
    assert any("never returned 987654" in text for text in model.heard)


@pytest.mark.parametrize(("cool", "heat"), [(30, 29.5), (12, 10), (35, 21), (24, None)])
def test_never_proposes_an_unsafe_setpoint(cool: float, heat: float | None) -> None:
    """Even a model that insists on it does not get through."""
    call = finish("setpoint_out_of_reach", "The cooling setpoint", "setpoint", cool_setpoint=cool, heat_setpoint=heat)
    finding, model = diagnose("setpoint_out_of_reach-0", *[call] * 8)
    assert "give both setpoints" in model.heard[-1]
    assert finding.source == "rules"
    assert (finding.proposal.cool_setpoint, finding.proposal.heat_setpoint) == (24, 21)


@pytest.mark.parametrize("calls", [(), (("open_all_doors", {}),), (("finish", {"cause": "aliens"}),)])
def test_falls_back_to_the_rules(calls: tuple[Any, ...]) -> None:
    """A model that talks, calls unknown tools or answers nonsense does not stop the diagnosis."""
    finding, _ = diagnose("reheat_valve_leaking-0", *calls)
    assert (finding.cause, finding.source) == ("reheat_valve_leaking", "rules")


def test_accepts_rounded_numbers_only() -> None:
    """27.04 may become 27, but 27 may not become 35."""
    seen = "temperature 27.04, airflow 288.31"
    good = finish("heat_load_too_high", "27 °C at 290 L/s")[1]
    bad = finish("heat_load_too_high", "35 °C at 290 L/s")[1]
    assert isinstance(check(json.dumps(good), seen), Finding)
    assert "never returned 35" in str(check(json.dumps(bad), seen))


def server(answer: Callable[[httpx.Request], httpx.Response]) -> httpx.Client:
    """Create a client that talks to a function."""
    return httpx.Client(base_url="http://test/", transport=httpx.MockTransport(answer))


def test_signs_in_again_when_the_token_has_expired() -> None:
    """The agent runs for weeks, a token for hours."""
    seen = []

    def answer(request: httpx.Request) -> httpx.Response:
        seen.append((request.method, request.url.path, request.headers.get("Authorization")))
        if request.url.path.endswith("/auth/token"):
            assert json.loads(request.content) == {"email": "agent@x", "password": "secret"}
            return httpx.Response(200, json={"token": "fresh"})
        return (
            httpx.Response(200, json=[])
            if request.headers.get("Authorization") == "Bearer fresh"
            else httpx.Response(401)
        )

    assert PlenumApi(server(answer), "agent@x", "secret").zones(1) == []
    assert [path for _, path, _ in seen] == ["/api/v1/zones", "/api/v1/auth/token", "/api/v1/zones"]


def test_saves_a_finding_in_the_words_of_the_api() -> None:
    """The proposal waits on the platform until somebody approves it."""
    sent = {}

    def answer(request: httpx.Request) -> httpx.Response:
        sent.update(path=request.url.path, body=json.loads(request.content))
        return httpx.Response(200, json={})

    finding, _ = diagnose("setpoint_out_of_reach-0")
    PlenumApi(server(answer), "a", "b").save(Alarm(7, 1, "Zone", 1, "too-warm", "", ""), finding)
    assert sent["path"] == "/api/v1/alarms/7/diagnosis"
    assert sent["body"]["cause"] == "Setpoint out of reach"
    assert sent["body"]["proposal"] == {
        "action": "setpoint",
        "reason": "The system cannot reach the current setpoint.",
        "coolSetpoint": 24.0,
        "heatSetpoint": 21.0,
    }


def test_reads_tool_calls_of_an_openai_compatible_server() -> None:
    """Content may be null when the model only calls tools."""
    calls = [{"id": "1", "type": "function", "function": {"name": "read_history", "arguments": "{}"}}]

    def answer(request: httpx.Request) -> httpx.Response:
        assert request.url.path == "/chat/completions"
        assert json.loads(request.content)["temperature"] == 0
        return httpx.Response(200, json={"choices": [{"message": {"content": None, "tool_calls": calls}}]})

    assert ChatModel(server(answer), "m").complete([], []) == {"role": "assistant", "content": "", "tool_calls": calls}


def test_uses_the_rules_while_the_model_is_down() -> None:
    """An operator gets a diagnosis even when the model server does not answer."""
    case = CASES["damper_stuck-0"]
    model = ChatModel(server(lambda _: httpx.Response(503)), "m")
    finding = Investigator(model, case).diagnose(case.alarm)
    assert (finding.cause, finding.source) == ("damper_stuck", "rules")
