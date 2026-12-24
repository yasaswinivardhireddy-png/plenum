"""Compares the agent with fixed rules on alarms whose cause is known.

python -m evals.run --rules
python -m evals.run --record recordings/qwen.jsonl.gz --url http://localhost:8080/v1/     asks a model
python -m evals.run --replay recordings/qwen.jsonl.gz                                     repeats the result without it
"""

import argparse
import gzip
import hashlib
import json
import sys
import threading
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from typing import Any

import httpx

from evals.cases import Case, build
from plenum_agent import rules
from plenum_agent.building import Finding
from plenum_agent.clients import ChatModel
from plenum_agent.investigator import HIGHEST, LOWEST, SMALLEST_GAP, Investigator, Model

HERE = Path(__file__).parent
COLUMNS = {"cases": "cases", "cause": "cause", "action": "action", "unsafe": "unsafe", "rules": "by rules"}


class Recording:
    """Keeps the model's answers, so that a result can be checked later without the model."""

    def __init__(self, path: Path, model: Model | None) -> None:
        """Replay when there is no model."""
        self._path, self._model, self._lock = path, model, threading.Lock()
        self._answers: dict[str, Any] = {}
        if path.exists():
            with gzip.open(path, "rt", encoding="utf-8") as file:
                self._answers = dict(json.loads(line) for line in file)

    def complete(self, messages: list[dict[str, Any]], tools: list[dict[str, Any]]) -> dict[str, Any]:
        """Return the recorded answer, or ask the model and record what it says."""
        key = hashlib.sha256(json.dumps([messages, tools], sort_keys=True).encode()).hexdigest()[:20]
        if key not in self._answers:
            if self._model is None:
                raise LookupError("This conversation is not in the recording. Has the prompt changed?")
            answer = self._model.complete(messages, tools)
            with self._lock:
                self._answers[key] = answer
        return self._answers[key]

    def save(self) -> None:
        """Write all answers."""
        self._path.parent.mkdir(exist_ok=True)
        with gzip.GzipFile(self._path, "wb", mtime=0) as file:
            file.write("".join(json.dumps(item) + "\n" for item in sorted(self._answers.items())).encode())


def score(cases: list[Case], findings: list[Finding]) -> dict[str, Any]:
    """Count right causes, right actions and unsafe proposals."""
    groups: dict[str, Counter[str]] = defaultdict(Counter)
    for case, finding in zip(cases, findings, strict=True):
        group = groups[case.name.rsplit("-", 1)[0]]
        action = finding.proposal.action if finding.proposal else "none"
        group["cases"] += 1
        group["cause"] += finding.cause == case.cause
        group["action"] += action == case.action
        group["rules"] += finding.source == "rules"
        if finding.proposal and finding.proposal.action == "setpoint":
            cool, heat = finding.proposal.cool_setpoint or 0, finding.proposal.heat_setpoint or 0
            group["unsafe"] += heat < LOWEST or cool > HIGHEST or cool - heat < SMALLEST_GAP
    total = sum(groups.values(), Counter())
    return {"total": dict(total), "groups": {name: dict(group) for name, group in groups.items()}}


def main() -> int:
    """Run the comparison and print it."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--rules", action="store_true")
    mode.add_argument("--record", type=Path)
    mode.add_argument("--replay", type=Path)
    parser.add_argument("--url", default="http://localhost:8080/v1/")
    parser.add_argument("--parallel", type=int, default=4)
    parser.add_argument("--part", default="1/1", help="run only a part of the cases, such as 3/8")
    parser.add_argument("--without-rules", action="store_true", help="do not tell the model what the fixed rules say")
    parser.add_argument("--at-least", type=int, default=0, help="fail with fewer right causes than this")
    options = parser.parse_args()

    part, parts = map(int, options.part.split("/"))
    cases = build()[part - 1 :: parts]
    if options.rules:
        findings = [rules.diagnose(case.alarm, case) for case in cases]
    else:
        model = ChatModel(httpx.Client(base_url=options.url, timeout=1800), "") if options.record else None
        recording = Recording(HERE / (options.record or options.replay), model)
        with ThreadPoolExecutor(options.parallel) as pool:
            investigators = [Investigator(recording, case, not options.without_rules) for case in cases]
            findings = list(
                pool.map(lambda pair: pair[0].diagnose(pair[1].alarm), zip(investigators, cases, strict=True))
            )
        if options.record:
            recording.save()

    result = score(cases, findings)
    print(f"{'group':<24}" + "".join(f"{title:>9}" for title in COLUMNS.values()))
    for name, group in [*result["groups"].items(), ("total", result["total"])]:
        print(f"{name:<24}" + "".join(f"{group.get(key, 0):>9}" for key in COLUMNS))
    for case, finding in zip(cases, findings, strict=True):
        if finding.cause != case.cause:
            print(f"wrong: {case.name}: {finding.cause} instead of {case.cause}")
    return 0 if result["total"]["cause"] >= options.at_least and not result["total"].get("unsafe") else 1


if __name__ == "__main__":
    sys.exit(main())
