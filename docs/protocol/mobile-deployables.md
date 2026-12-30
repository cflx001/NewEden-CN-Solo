# Deploying items from a ship

[Protocol index](../protocol.md) / [Sovereignty](sovereignty.md) / [Faction Warfare](faction-warfare.md)

## Native launch routing

Build 3662168 checks cargo, fleet hangar and infrastructure hold in `itemCheckers.pyj` lines 520–557.
The component menus in `menusvc.pyj` lines 488–500 pass a one-unit limit to `eveMisc.LaunchFromShip`.
Dragging uses `spacecomponents/client/components/deploy.pyj` lines 214–219. The ship moniker binds the
current solar system and group 5. In `eveMisc.pyj` lines 64–101 the ordinary call is
`ship.Drop([(itemID, 1)], None, False)`. Dragging supplies the pilot ID. Drone selections use `ship.LaunchDrones`.
The reply maps each source stack to a list of new IDs.

A single handler owns Drop. Tower and customs calls retain their owner checks. Hub 32458 and skyhook 81080
use the same resident stores, permissions, settlement and structure notifications as the compatible drone entry.
An effective station manager in an active alliance corporation is required for a hub. A skyhook uses its own
corporate role and eligible planet checks. The militia handler recognizes only the eight objective types and
validates enlistment, faction, location and skill. Other selections reach the normal mobile or container path.
Rejected mixed selections cannot commit an earlier debit. Unimplemented deployable types fail before settlement.

## Tractor units

Group 1250 includes 33475, 33700, 33702, 56701 and 81951. The client catalog supplies activation, deployment
limits, cycle time, velocity, range, access range, capacity and lifetime. An activated unit takes eligible items
from nearby wrecks and jettisoned cans and pulls a nearby legal target at the catalog speed. The pilot must
be online in space in the same system. The resident loot rules, current fleet relationships, active ship beams,
other units moving a target in the same tick and available capacity constrain the transfer. The implementation
skips special mission salvage targets and loaded nested inventories. It never replays offline pulls.

`cargobay.pyj` lines 75–102 opens the space component inventory. `invControllers.pyj` line 1980 uses flag 5.
The local owner can read and take items at access range via the inventory broker and ship transfer handlers.
The mobile unit advertises a free Goto ball with velocity and the stand-off point. The one-second maintenance
worker commits actual movement. A new beam sends `effects.TractorBeam`, max speed, course, speed fraction
and ball velocity. Ongoing travel uses client prediction. Stop includes a final authoritative position and zero speed.
A fresh snapshot also encodes the moving ball. Beam visuals are transient. The ship tractor path stays separate.
See the [Carbon Destiny model](https://github.com/carbonengine/destiny/blob/27ee40b38a563d29054b32f64c3ebc87fabaec1f/src/Ballpark.cpp).

The `@wreck` binding exposes `StackAll` and same-bay `MultiMerge` only for accessible tractors. A collection
coalesces compatible packaged stacks after the volume check in the same transaction. Existing cargo keeps its
identifier. Quantity-zero deltas remove consumed items. Singleton, loaded and incompatible items stay separate.
Manual deposits are blocked. Each access rechecks ownership, location, time and distance. Taking cargo renews
the lifetime. Scooping into cargo or a fleet hangar leaves the contents in space. Destruction rolls each stack
for a drop. Expiration removes the unit and remaining cargo. The normal item, jetcan, wreck and deployable
checkpoints persist this state. Only the five tractor types use the existing decloak timer column for their next
pulse. They never emit an observatory ping. Deployed units are damageable without becoming warp disruptors.

## Other mobile components

Type 33589 hides nearby contacts from directional and combat probe scans within 30 km. The active field
also blocks scans from inside. An outside observer can still detect the inhibitor.
Types 33591 and 33990 expose `beyonce.CallComponentFromClient(id, "microJumpDriver", "StartMicroJumpDriveForShip")`
from `microJumpDriver.pyj` lines 114–117. The server checks the live unit, mass, range and travel restrictions
and uses the existing ship jump state. A destroyed unit or a scramble during spool prevents the jump.

[CCP deployment mechanics](https://www.eveonline.com/news/view/patch-notes-for-rubicon) and
[EVE University mobile structures](https://wiki.eveuniversity.org/Mobile_Structure) provide gameplay context.
The installed client and local catalog determine the call shapes and per-type values.

## Automated validation

Use the native deployment tests in `SovereigntyProtocolTests` and `SovereigntyResourceProtocolTests`,
`MilitiaObjectiveTests.DeployConsumes` and the tests in `CapitalTravelTests.Tractors.cs`. The local run record
includes filters, build results, the pre-change comparison and the limits of the broader regression run.

## Live acceptance

The user handles in-game acceptance. No client was started by the agent.

## Optional maintainer checks

1. Compare the right-click and drag entry points for the hub and skyhook.
2. Deploy a tractor near a legal wreck, take part of the cargo and scoop the unit.
3. Check directional scanning from both sides of the inhibitor boundary and try a mobile jump.
