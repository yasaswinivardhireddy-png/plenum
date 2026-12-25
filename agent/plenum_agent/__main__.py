"""Watches for new alarms and explains them, one after the other."""

import logging
import os
import time
from zoneinfo import ZoneInfo

import httpx

from plenum_agent.clients import ChatModel, PlenumApi
from plenum_agent.investigator import Investigator

log = logging.getLogger("plenum_agent")


def main() -> None:
    """Run until the process is stopped."""
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(message)s")
    api = PlenumApi(
        httpx.Client(base_url=os.environ["PLENUM_URL"], timeout=30),
        os.environ["PLENUM_EMAIL"],
        os.environ["PLENUM_PASSWORD"],
    )
    headers = {"Authorization": f"Bearer {os.environ['MODEL_KEY']}"} if os.environ.get("MODEL_KEY") else {}
    model = ChatModel(
        httpx.Client(base_url=os.environ["MODEL_URL"], headers=headers, timeout=300), os.environ.get("MODEL_NAME", "")
    )
    investigator = Investigator(model, api, ZoneInfo(os.environ.get("BUILDING_TIMEZONE", "Asia/Kolkata")))
    while True:
        explain_open_alarms(api, investigator)
        time.sleep(5)


def explain_open_alarms(api: PlenumApi, investigator: Investigator) -> None:
    """Explain every alarm that nobody has explained yet. One that fails must not keep the others waiting."""
    try:
        alarms = api.undiagnosed_alarms()
    except httpx.HTTPError as error:
        log.warning("Trying again later: %s", error)
        return
    for alarm in alarms:
        started = time.monotonic()
        try:
            finding = investigator.diagnose(alarm)
            api.save(alarm, finding)
        except httpx.HTTPError as error:
            log.warning("Alarm %s has to wait: %s", alarm.id, error)
            continue
        log.info("Alarm %s: %s (%s, %.0f s)", alarm.id, finding.cause, finding.source, time.monotonic() - started)


if __name__ == "__main__":
    main()
