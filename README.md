# Plenum

[![CI](https://github.com/yasaswinivardhireddy-png/plenum/actions/workflows/ci.yml/badge.svg)](https://github.com/yasaswinivardhireddy-png/plenum/actions/workflows/ci.yml)

**A multi-tenant platform that watches and controls the climate of commercial buildings, from the firmware in the room to
the browser.**

A controller in each room keeps the temperature. A gateway in the building reads the controllers and passes the readings
on to the cloud, where services store them, notice what is wrong and show it to the operators. An operator can change a
setpoint in the browser, and a moment later the controller in the room confirms it. An AI agent looks into every alarm
and proposes what to do. A person decides.

> The plenum is the space above the ceiling that carries the air to every room of a building.

![The dashboard with live rooms, one of them too warm](docs/images/overview.png)

**Status:** portfolio project. The rooms are simulated, and the Azure services run as emulators on one machine. See
[Limits](#limits).

## Results

CI measures these with every part in a container, all on one machine with 4 processor cores.

| | |
|---|---|
| Readings lost or stored twice when the ingest service is killed 5 times in the middle of its work | **0 of 300,000** |
| Time for a setpoint from the API to the room controller and back | 0.1 s (median), 0.2 to 0.4 s (95th percentile) |
| Gap in the history after half a minute without internet | none |
| Causes of alarms that the agent finds | 82 of 84, fixed rules alone 72 |
| Random packets that the BACnet parser survives in every CI run | more than 45 million |
| Time until a broken part raises an alarm | 17 to 41 minutes of building time, 15 of them to avoid false alarms |

There is no throughput in this list, because the Event Hubs emulator
[throttles](https://github.com/Azure/azure-event-hubs-emulator-installer/issues/79) everybody who uses it.

## How it works

```mermaid
flowchart LR
    subgraph B [Building]
        C1[Room controllers<br/>C++, FreeRTOS] ---|BACnet/IP| G[Edge gateway<br/>.NET on Linux]
    end
    G -->|MQTT| H[Azure IoT Hub]
    H --> E[Event Hubs]
    E --> I[Ingest<br/>.NET]
    I --> T[(Table Storage<br/>history)]
    I --> M[(MongoDB<br/>current state)]
    I --> S[(SQL Server<br/>tenants, alarms)]
    A[API<br/>ASP.NET Core] --> T & M & S
    A -->|commands| H
    W[Dashboard<br/>React, Redux] --> A
    K[Commissioning<br/>Angular, NgRx] --> A
    A -->|SOAP, proxy| L[Work orders<br/>ASP.NET Web Forms]
    P[Diagnosis agent<br/>Python, LLM] --> A
```

| Folder | What it is | Built with |
|---|---|---|
| [firmware](firmware) | Room controller: control loop, simulated room, BACnet/IP server | C++17, FreeRTOS, CMake, GoogleTest, libFuzzer |
| [platform](platform) | Edge gateway, ingest service, API with REST, MVC pages and live updates | C#, .NET 10, ASP.NET Core MVC, SignalR, Entity Framework Core, YARP |
| [web](web) | Dashboard for operators | React, TypeScript, Redux Toolkit, SCSS |
| [console](console) | Commissioning console for technicians | Angular, NgRx, SCSS |
| [legacy](legacy) | The work-order system that was there before | ASP.NET Web Forms, SOAP (ASMX), .NET Framework 4.8 |
| [agent](agent) | Finds the cause of alarms | Python, any OpenAI-compatible model |
| [styles](styles) | One theme for all four front ends | SCSS, Bootstrap |
| [deploy](deploy) | Containers, demo customers, Jenkins | Docker Compose, Jenkins |

## Decisions worth a question

**A message may arrive twice, but it counts once.** The gateway deletes a message only after IoT Hub has confirmed it, and
the ingest service moves its checkpoint only after everything is stored. After a crash, some messages therefore come
again. Every write can be repeated without changing the result: a reading has its time in its key, an older state never
replaces a newer one, and an alarm carries the time of the reading that raised it. The [load test](platform/bench) kills
the service five times to prove this. When I swapped storing and confirming, it failed, so it would notice.

**The database keeps the customers apart.** SQL Server gets the tenant once per connection, read-only, and filters every
query by it. A query without a `WHERE` clause still returns one customer's rows. The tests try all of this from outside.

**Three stores, one reason each.** SQL Server holds what must be right and belongs together. MongoDB holds the current
state of each room, which changes every few seconds. Table Storage holds the history: one partition per site and hour
makes a round of 100 rooms one write, and a day of one room 24 small parallel reads.

**A command is a question, not a message.** Setpoints travel as direct methods of IoT Hub, so the operator learns whether
the controller has taken them. The controller's priority list decides if somebody else has a say. Repeating a request
with the same key never changes a room twice.

**The old system stays.** The work-order portal keeps running behind a proxy that signs who the user is. New screens can
replace it page by page.

**Rules read numbers, the model reads notes.** The first agent let a language model run the whole investigation. A 4B
model found 3 of 9 causes that way, and 5 when it knew what fixed rules say. The rules alone found 8. So now the rules
read the numbers, and the model answers the one question they cannot: does this work order say that the cooling is off
right now? It has to quote the words, and code checks that they are there. On 84 cases the rules find 72 causes, both
together 82. The two mistakes are a note in Hindi, and a text that claims work is going on when there is none.

More: [storyboards](docs/storyboards.md) from customer requirements, and [security](docs/security.md) with the test for
each requirement.

## Run it

You need Docker. The first start takes some minutes.

```sh
./deploy/init.sh                # writes random secrets to .env
docker compose up --build       # then open http://localhost:5080
```

Sign in as `operator@meridian.example` or `admin@meridian.example` with the `DEMO_PASSWORD` from `.env`. The simulated
rooms run 60 times faster than real ones. To break one, write a fault (2 to 6) to its object `MSV:1` with any BACnet
tool, or let the end-to-end tests do it.

The work-order portal needs Windows: see [legacy](legacy). The agent needs a model server: set `MODEL_URL`, `PLENUM_URL`,
`PLENUM_EMAIL` and `PLENUM_PASSWORD`, then run `python -m plenum_agent` in [agent](agent).

Tests, by folder:

```sh
cmake -S firmware -B out/firmware && cmake --build out/firmware && ctest --test-dir out/firmware
dotnet test --project tests/Plenum.UnitTests          # in platform
npm test                                              # in web and in console
pytest                                                # in agent
dotnet test WorkOrders.Tests                          # in legacy, on Windows
./platform/bench/run.sh                               # load test with crashes, needs Docker on Linux
```

## Limits

- Nothing here has run on real Azure. Event Hubs and Storage are Microsoft's emulators, the document database is the
  open-source engine of Azure DocumentDB, and IoT Hub is a [stand-in](platform/src/Plenum.DevHub) that I wrote because
  there is no emulator. The gateway and the API use the official Azure SDKs against it.
- The rooms are a simple heat balance. Real buildings have draughts, sun, broken wires and people who open windows.
- The faults of the evaluation come from the same simple model, so the fixed rules look better than they would in reality.
- Measured on one machine with everything on it. The numbers compare designs; they are not a capacity plan.
