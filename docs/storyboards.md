# Storyboards

Each storyboard starts with something a customer said. The frames show what the person sees and what the system does.
The last line of each names the test that plays the story, so that a story cannot quietly stop working.

## 1. "The board room is too warm and our visitors arrive in an hour"

*Olivia, operator. She must be able to help within a minute, and know that the building has really done it.*

| | She sees | She does | The system |
|---|---|---|---|
| 1 | Overview. The board room says **Warm**, 26.4 °C | Opens the room | Shows live readings of all rooms |
| 2 | Temperature and airflow of the last hour, with the setpoints as a band | Chooses *Change setpoint* | |
| 3 | A dialog with both setpoints and a reason | Enters 22.5 °C, "Visitors at 11", sends | Checks the limits, writes the audit log, sends the command through the gateway to the controller |
| 4 | *Confirmed by the controller in 34 ms* | Goes back to work | Reads the value back from the controller. The chart shows the new band |
| 4b | *The gateway of this building is offline. Nothing was changed.* | Chooses *Retry* later | Sends the same change again under the same key, so it can never be applied twice |

![The controller has confirmed the new setpoint](images/setpoint.png)

Test: `StackTests.A_setpoint_travels_from_the_browser_to_the_controller_and_back`, `e2e/stories.spec.ts`

## 2. "We only hear about broken equipment when tenants complain"

*Facility manager. Faults should find us, not the other way round.*

| | They see | They do | The system |
|---|---|---|---|
| 1 | A new alarm: *Cafeteria, too warm for 10 minutes* | | Watches every reading |
| 2 | Under the alarm: *Reheat valve leaking, 70% confidence*, the readings that show it, and a proposal | Reads the evidence | The agent has looked at the readings and at the open work orders |
| 3 | *Create a work order?* | Approves | Creates the work order in the maintenance system the company already has |
| 4 | The work order number as a link | | The alarm ends by itself when the room is comfortable again |

![An alarm with its probable cause, the evidence and a proposal](images/alarm.png)

The agent can propose, but it cannot act. Test: `StackTests.Every_kind_of_fault_raises_an_alarm_and_the_repair_clears_it`,
`ApiTests.Carries_out_an_approved_proposal_once_even_when_two_people_approve`, `e2e/stories.spec.ts`, `agent/tests`

## 3. "The electrician has installed forty new controllers"

*Asha, administrator, standing in the building with a tablet.*

| | She sees | She does | The system |
|---|---|---|---|
| 1 | Forty new, unassigned controllers in the commissioning console | Selects those of floor 3 | The gateway finds new controllers on the network by itself |
| 2 | A name pattern and a preview: *Room 1 ... Room 12* | Confirms | Assigns them one after the other and shows the progress |
| 3 | *11 assigned, 1 failed: this controller is already assigned* | Corrects and tries again | Keeps the 11 that worked |
| 4 | The first temperatures | | Readings count from the moment of the assignment |

![The commissioning console with six controllers](images/console.png)

Test: `StackTests.A_new_controller_appears_and_can_be_assigned`, `e2e/stories.spec.ts`, `console/src`

## 4. "Our maintenance team will not learn another system"

*Ravi, technician. He has used the work-order portal for ten years.*

| | He sees | He does | The system |
|---|---|---|---|
| 1 | His usual list of work orders, now inside Plenum and without another password | Opens the new one | A proxy signs who he is; the old application checks the signature |
| 2 | The alarm, the readings and the probable cause in the description | Repairs the valve, closes the order | The alarm ends when the room is comfortable again |
| 3 | | Enters an order for tomorrow: *Chiller off from 8 to 12* | The agent reads it. Warm rooms tomorrow morning are then explained, and nobody is sent out |

Test: `legacy/WorkOrders.Tests/PlatformTests.cs`

## 5. "The auditor wants to know who changed what"

*Asha again. An answer that somebody could have edited is worth nothing.*

| | She sees | She does | The system |
|---|---|---|---|
| 1 | The audit log: time, person, action, reason | Shows it to the auditor | SQL Server keeps it in an append-only ledger table, which nobody can change |
| 2 | A user who has left the company | Disables the account | Every open session of that user ends within 15 seconds |

Test: `DatabaseTests.The_audit_log_can_be_extended_but_not_changed`, `AdminPageTests`
