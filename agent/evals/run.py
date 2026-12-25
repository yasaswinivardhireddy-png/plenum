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

from evals.cases import build
from plenum_agent import rules
from plenum_agent.clients import ChatModel
from plenum_agent.investigator import Investigator, Model

HERE = Path(__file__).parent
COLUMNS = {"cases": "cases", "cause": "cause", "action": "action"}


class Recording:
    """Keeps the model's answers, so that a result can be checked later without the model."""

    def __init__(self, path: Path, model: Model | None) -> None:
        """Replay when there is no model."""
        self._path, self._model, self._lock = path, model, threading.Lock()
        self._answers: dict[str, Any] = {}
        self._used: dict[str, Any] = {}
        if path.exists():
            with gzip.open(path, "rt", encoding="utf-8") as file:
                self._answers = dict(json.loads(line) for line in file)

    def ask(self, prompt: str, schema: dict[str, Any]) -> str:
        """Return the recorded answer, or ask the model and record what it says."""
        key = hashlib.sha256(json.dumps([prompt, schema], sort_keys=True).encode()).hexdigest()[:20]
        if key not in self._answers:
            if self._model is None:
                raise LookupError("This question is not in the recording. Has the prompt changed?")
            answer = self._model.ask(prompt, schema)
            with self._lock:
                self._answers[key] = answer
        self._used[key] = self._answers[key]
        return self._used[key]

    def save(self) -> None:
        """Write the answers of this run. Those to earlier versions of a question go."""
        self._path.parent.mkdir(exist_ok=True)
        with gzip.GzipFile(self._path, "wb", mtime=0) as file:
            file.write("".join(json.dumps(item) + "\n" for item in sorted(self._used.items())).encode())


def main() -> int:
    """Run the comparison and print it."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--rules", action="store_true")
    mode.add_argument("--record", type=Path)
    mode.add_argument("--replay", type=Path)
    parser.add_argument("--url", default="http://localhost:8080/v1/")
    parser.add_argument("--parallel", type=int, default=1)
    parser.add_argument("--at-least", type=int, default=0, help="fail with fewer right causes than this")
    options = parser.parse_args()

    cases = build()
    if options.rules:
        findings = [rules.diagnose(case.alarm, case) for case in cases]
    else:
        model = ChatModel(httpx.Client(base_url=options.url, timeout=1800), "") if options.record else None
        recording = Recording(HERE / (options.record or options.replay), model)
        with ThreadPoolExecutor(options.parallel) as pool:
            findings = list(pool.map(lambda case: Investigator(recording, case).diagnose(case.alarm), cases))
        if options.record:
            recording.save()

    groups: dict[str, Counter[str]] = defaultdict(Counter)
    for case, finding in zip(cases, findings, strict=True):
        action = finding.proposal.action if finding.proposal else "none"
        for group in (case.group, "total"):
            groups[group].update(cases=1, cause=finding.cause == case.cause, action=action == case.action)
    total = groups.pop("total")
    print(f"{'group':<24}" + "".join(f"{title:>9}" for title in COLUMNS.values()))
    for name, group in [*groups.items(), ("total", total)]:
        print(f"{name:<24}" + "".join(f"{group[key]:>9}" for key in COLUMNS))
    for case, finding in zip(cases, findings, strict=True):
        if finding.cause != case.cause:
            note = case.orders[0]["description"] if case.orders else ""
            print(f"wrong: {finding.cause} instead of {case.cause}: {note}")
    return 0 if total["cause"] >= options.at_least else 1


if __name__ == "__main__":
    sys.exit(main())
