# Security

A building platform connects the internet to equipment that moves air, heat and doors. This page lists what could go
wrong, what stops it, and the test that proves it. It follows the seven requirement groups of IEC 62443, the security
standard for automation systems. It is a design aid, not a certificate.

## Trust boundaries

```mermaid
flowchart LR
    subgraph building [Building network]
        C[Room controllers] --- G[Edge gateway]
    end
    G -->|MQTT over TLS, outgoing only| H[Azure IoT Hub]
    H --> I[Ingest]
    subgraph cloud [Cloud network]
        I --> D[(Databases)]
        A[API] --> D
    end
    B[Browser] -->|HTTPS| A
    A -->|signed headers| L[Legacy portal]
    M[Diagnosis agent] -->|own role| A
```

## Requirements and controls

| IEC 62443 | What could go wrong | What stops it | Proof |
|---|---|---|---|
| **1 Identification** | Somebody pretends to be a gateway | Each gateway has its own key. IoT Hub checks it and stamps the sender on every message | `IotHubTests.Refuses_a_device_with_the_wrong_key` |
| | A token is changed or a password is guessed | Signed tokens, PBKDF2 hashes, 10 sign-ins per minute, the same answer and the same delay for unknown addresses | `ApiTests.Refuses_a_changed_token`, `Limits_the_number_of_sign_in_attempts` |
| **2 Use control** | A customer reads or changes the data of another one | SQL Server row-level security: the tenant is set once per connection, read-only, from the verified token. MongoDB and Table Storage are only reached through classes that ask for the tenant first | `ApiTests.Hides_everything_that_belongs_to_another_tenant`, `DatabaseTests` |
| | A hacked gateway writes data of another customer | The tenant comes from the platform's own list of gateways, never from the message | `IngestTests.Decides_by_the_gateway_whose_reading_it_is` |
| | Somebody does more than their role allows, or keeps old rights | Roles are checked on the server. A changed or disabled account loses access within 15 seconds | `ApiTests.Allows_each_role_its_own_actions_only`, `AdminPageTests` |
| | The AI agent is tricked by text in a work order | The model only answers whether a work order announces cooling work. It is not asked when a part is broken, its quote has to be in the text, and it can propose but not act | `agent/tests`, group *attack* of the evaluation |
| **3 Integrity** | A command sets a dangerous temperature | Limits are checked in the API, in the gateway and in the controller | `ApiTests.Refuses_unsafe_setpoints_before_they_reach_the_building`, `WritePropertyTest` |
| | A broken packet crashes a controller | The parser checks every length, uses no dynamic memory, and is fuzzed on every push | CI job *Firmware* |
| | Somebody hides what they did | The audit log is an append-only ledger table of SQL Server | `DatabaseTests.The_audit_log_can_be_extended_but_not_changed` |
| | A foreign website sends a form in the user's name | The API takes tokens only, no cookies. Forms carry a token, cookies are `SameSite=Strict` | `AdminPageTests.Is_closed_to_everybody_else` |
| **4 Confidentiality** | Secrets end up in the repository or in an image | `deploy/init.sh` creates random secrets on each machine. In Azure: managed identities and Key Vault | `.gitignore`, secret scanning |
| | A script from elsewhere reads the page | Content Security Policy without inline scripts or styles | `ApiTests.Sends_strict_security_headers` |
| **5 Restricted data flow** | An attacker moves from the office network to the controllers | Controllers sit in a network of their own. The gateway opens connections to the cloud, and nothing connects to the gateway | Networks in `compose.yaml` |
| | A service with a security hole reaches everything | Each container sees only what it needs, runs without rights, without a shell and with a read-only disk. The database login cannot change the rules | `DatabaseTests.The_services_cannot_change_the_rules` |
| **6 Response** | Nobody notices | Silent equipment raises an alarm after a minute. Every change is in the audit log | `IngestTests.Raises_and_clears_an_alarm_for_a_silent_zone` |
| **7 Availability** | One customer uses up the capacity | Request limits per tenant | `Program.cs` |
| | The internet or a service fails | The gateway keeps a day of readings, controllers work on their own, repeated messages change nothing | `StackTests.An_internet_outage_leaves_no_gap_in_the_history`, CI job *Load test with crashes* |

## Known gaps

- BACnet/IP itself has no authentication. Whoever is on the building network can write to a controller. The newer
  BACnet/SC adds certificates; the simulated controllers do not support it.
- Sign-in uses local accounts without a second factor. A real installation would use Microsoft Entra ID.
- Whoever may write work orders can claim that work is going on, and the agent may believe it. It never closes an alarm,
  and it shows the words it relied on.
- Between the proxy and the legacy portal, a captured request could be repeated for 60 seconds. That link needs TLS.
