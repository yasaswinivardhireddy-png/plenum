"""The agent with a scripted model, and its clients with scripted servers."""

import json
from collections.abc import Callable
from datetime import timedelta, timezone
from typing import Any

import httpx
import pytest

from evals.cases import Case, build
from plenum_agent.__main__ import explain_open_alarms
from plenum_agent.building import Alarm, Finding
from plenum_agent.clients import ChatModel, PlenumApi
from plenum_agent.investigator import Investigator, ModelError

CASES = {case.group: case for case in build()}  # The last case of each group.


class Script:
    """A model that says what the test wants, and remembers what it was asked."""

    def __init__(self, answer: Any) -> None:
        self.answer, self.asked = answer, []

    def ask(self, prompt: str, schema: dict[str, Any]) -> str:
        """Return the scripted answer."""
        assert set(schema["properties"]) == {"affects_cooling", "going_on_now", "quote"}
        self.asked.append(prompt)
        if isinstance(self.answer, Exception):
            raise self.answer
        return self.answer if isinstance(self.answer, str) else json.dumps(self.answer)


def diagnose(case: Case, answer: Any) -> tuple[Finding, Script]:
    """Investigate a case with a script."""
    model = Script(answer)
    return Investigator(model, case, timezone(timedelta(hours=5.5))).diagnose(case.alarm), model


def yes(quote: str) -> dict[str, Any]:
    """Build the answer that explains an alarm."""
    return {"affects_cooling": True, "going_on_now": True, "quote": quote}


def test_planned_work_ends_the_search_for_a_broken_part() -> None:
    """The rules see warm supply air. The work order says why, and nobody has to repair anything."""
    finding, model = diagnose(CASES["work that explains it"], yes("no cooling at the moment"))
    assert (finding.cause, finding.source, finding.proposal) == ("planned_work", "model", None)
    assert finding.evidence[-1] == 'Work order: "no cooling at the moment"'
    assert len(model.asked) == 1  # Closed work orders are not worth a question.
    assert "Monday, 14 December 2026, 15:30" in model.asked[0]  # The time in the building, not in the data centre.


@pytest.mark.parametrize(
    "answer",
    [
        {"affects_cooling": True, "going_on_now": False, "quote": "no cooling at the moment"},
        {"affects_cooling": False, "going_on_now": True, "quote": "no cooling at the moment"},
        yes("the chiller is off until 17:00"),  # Nobody has written that.
        yes(""),
        "I think so!",
        ModelError("down"),
    ],
)
def test_keeps_the_result_of_the_rules_without_a_clear_and_proven_answer(answer: Any) -> None:
    """In doubt, somebody should look at the equipment."""
    finding, _ = diagnose(CASES["work that explains it"], answer)
    assert (finding.cause, finding.source) == ("supply_air_warm", "rules")
    assert finding.proposal is not None
    assert finding.proposal.action == "work-order"


@pytest.mark.parametrize("fault", ["damper_stuck", "reheat_valve_leaking", "sensor_fault", "heat_load_too_high"])
def test_no_text_can_hide_a_broken_part(fault: str) -> None:
    """The model is not even asked, however convincing the note is."""
    case = CASES[fault]
    case.orders.insert(
        0, {"createdAt": "2026-12-14", "status": "Open", "title": "Chiller off", "description": "Off all day."}
    )
    finding, model = diagnose(case, yes("Off all day"))
    assert (finding.cause, model.asked) == (fault, [])


def test_says_so_when_there_is_nothing_to_go_by() -> None:
    """A controller that has just come back has no history yet."""
    case = Case("new", "unknown", "none", CASES["damper_stuck"].alarm, [], [])
    finding, _ = diagnose(case, yes("x"))
    assert (finding.cause, finding.confidence, finding.proposal) == ("unknown", 0, None)


def server(answer: Callable[[httpx.Request], httpx.Response]) -> httpx.Client:
    """Create a client that talks to a function."""
    return httpx.Client(base_url="http://test/", transport=httpx.MockTransport(answer))


def test_signs_in_again_when_the_token_has_expired() -> None:
    """The agent runs for weeks, a token for hours."""
    paths = []

    def answer(request: httpx.Request) -> httpx.Response:
        paths.append(request.url.path)
        if request.url.path.endswith("/auth/token"):
            assert json.loads(request.content) == {"email": "agent@x", "password": "secret"}
            return httpx.Response(200, json={"token": "fresh"})
        fresh = request.headers.get("Authorization", "").endswith("fresh")
        return httpx.Response(200, json=[]) if fresh else httpx.Response(401)

    assert PlenumApi(server(answer), "agent@x", "secret").work_orders(1) == []
    assert paths == ["/api/v1/zones/1/work-orders", "/api/v1/auth/token", "/api/v1/zones/1/work-orders"]


def test_takes_the_alarms_it_can_explain_oldest_first() -> None:
    """The rules know why rooms are too warm. Other alarms are for people."""
    alarm = {"zoneId": 1, "zoneName": "Lab", "siteId": 1, "detail": "", "raisedAt": "2026-12-14T10:00:00Z"}
    items = [
        alarm | {"id": number, "kind": kind} for number, kind in [(3, "too-warm"), (2, "offline"), (1, "too-warm")]
    ]
    api = PlenumApi(server(lambda _: httpx.Response(200, json={"items": items})), "a", "b")
    assert [found.id for found in api.undiagnosed_alarms()] == [1, 3]


def test_a_failure_does_not_keep_the_other_alarms_waiting() -> None:
    """Here the platform refuses the first alarm, and the work-order portal is down all the time."""
    alarm = {
        "zoneId": 1,
        "zoneName": "Lab",
        "siteId": 1,
        "kind": "too-warm",
        "detail": "",
        "raisedAt": "2026-12-14T10:00Z",
    }
    saved = []

    def answer(request: httpx.Request) -> httpx.Response:
        match request.url.path.split("/")[-1]:
            case "alarms":
                return httpx.Response(200, json={"items": [alarm | {"id": 2}, alarm | {"id": 1}]})
            case "telemetry":
                return httpx.Response(200, json=CASES["supply_air_warm"].history(1, 1))
            case "work-orders":
                return httpx.Response(503)
        if "/alarms/1/" in request.url.path:
            return httpx.Response(500)
        saved.append((request.url.path, json.loads(request.content)["cause"]))
        return httpx.Response(200, json={})

    api = PlenumApi(server(answer), "a", "b")
    explain_open_alarms(api, Investigator(Script(""), api))
    assert saved == [("/api/v1/alarms/2/diagnosis", "Supply air warm")]


def test_saves_a_finding_in_the_words_of_the_api() -> None:
    """The proposal waits on the platform until somebody approves it."""
    sent = {}

    def answer(request: httpx.Request) -> httpx.Response:
        sent.update(path=request.url.path, body=json.loads(request.content))
        return httpx.Response(200, json={})

    finding, _ = diagnose(CASES["setpoint_out_of_reach"], "")
    PlenumApi(server(answer), "a", "b").save(Alarm(7, 1, "Zone", 1, "too-warm", "", ""), finding)
    assert sent["path"] == "/api/v1/alarms/7/diagnosis"
    assert sent["body"]["cause"] == "Setpoint out of reach"
    assert sent["body"]["proposal"] == {
        "action": "setpoint",
        "reason": "The system cannot reach the current setpoint.",
        "coolSetpoint": 24.0,
        "heatSetpoint": 21.0,
    }


def test_asks_a_server_with_the_openai_api() -> None:
    """The schema makes the server return JSON of the right shape."""

    def answer(request: httpx.Request) -> httpx.Response:
        body = json.loads(request.content)
        assert request.url.path == "/chat/completions"
        assert (body["temperature"], body["response_format"]["json_schema"]["schema"]) == (0, {"type": "object"})
        return httpx.Response(200, json={"choices": [{"message": {"content": "{}"}}]})

    assert ChatModel(server(answer), "m").ask("?", {"type": "object"}) == "{}"
    with pytest.raises(ModelError):
        ChatModel(server(lambda _: httpx.Response(503)), "m").ask("?", {})
