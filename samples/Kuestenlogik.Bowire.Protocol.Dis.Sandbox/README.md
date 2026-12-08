# Sample — DIS sandbox

A map on which you place and move objects yourself. Every change goes out
as DIS v7 on UDP, so Bowire's **DIS** tab shows traffic you control — not
a fixed recording like the [replay sample](../Kuestenlogik.Bowire.Protocol.Dis.Sample/README.md).
What other sandboxes send shows on the same map, read-only. It looks like
the Bowire workbench, with the same choice of theme (system, light or dark;
the system's by default, dark where the system says nothing), but is a separate
app: it reaches Bowire only through the DIS traffic on the network.

```
map (MapLibre) ──► EntityStore ──► DisPublisher ──UDP/multicast──► Bowire DIS tab
      ▲                                                  │
      └── RemoteEntityStore ◄── DisReceiver ◄────────────┘ (other sandboxes)
```

The PDUs are encoded with [OpenDisNet](https://github.com/RejectKid/OpenDisNet),
not with this plugin's code, so the sandbox also checks Bowire's decoder
against an independent encoder.

## Run

1. **Start the sandbox**

   ```sh
   dotnet run --project samples/Kuestenlogik.Bowire.Protocol.Dis.Sandbox
   ```

   Open <http://localhost:5185>.

2. **Subscribe in Bowire** to `dis://239.1.2.3:3000`, for example with the
   replay sample's workbench (`dotnet run --project
   samples/Kuestenlogik.Bowire.Protocol.Dis.Sample`, then `/bowire` on the
   URL it logs, by default <http://localhost:5000/bowire>). Each object
   shows up as its own source entry, e.g. `Object 1 (1:3001:1)` with a
   `monitor` method; *Subscribe* on it streams that object's PDUs. The
   sandbox's entities have application id 3001; the replay sample's
   convoy is `1:1:1000`.

## Two sandboxes side by side

Two people moving their own forces against each other, each in their own
sandbox, see one shared picture: each sandbox shows the other's objects.

```sh
dotnet run --project samples/Kuestenlogik.Bowire.Protocol.Dis.Sandbox -- --urls http://localhost:5185
dotnet run --project samples/Kuestenlogik.Bowire.Protocol.Dis.Sandbox -- --urls http://localhost:5186 --Sandbox:ApplicationId=3002
```

- **Own application id each.** It is what tells the objects apart: both
  number theirs from 1, so with the same id Bowire takes `1:3001:1` of one
  for `1:3001:1` of the other. A sandbox that hears its own site and
  application from another sender says so in the status bar and ignores
  those PDUs.
- **Same target, same exercise.** Each sandbox listens where it sends (the
  target's port, joined to the multicast group) and drops other exercise
  ids. The port is shared, so both sandboxes and Bowire on one machine all
  receive. A unicast target reaches only one socket per machine; use the
  multicast default or a broadcast address there.
- **Read-only.** The other's objects are drawn in outline, listed under
  *Other simulations*, and show type, force, position, movement and their
  key-value pairs. They cannot be dragged, followed or edited.
- **Movement.** An object with a velocity moves on between two Entity
  States by dead reckoning FPW: position plus velocity times the time since.
- **Disappearing.** An object goes when it is deleted over there (an Entity
  State with the deactivated bit) or when nothing is heard of it for
  `RemoteTimeoutSeconds`, three heartbeat intervals (15 s) by default.

Received PDUs are decoded with OpenDisNet, like the sent ones are encoded:
Bowire's own decoder runs in Bowire anyway, and the sandbox stays an
independent implementation to check it against.

## What to try, and what Bowire should show

| In the sandbox | In Bowire |
|---|---|
| *New object*, click the map | an Entity State PDU, entity `1:3001:1`, marking `Object 1` |
| drag a marker | one Entity State with the new position, dead reckoning *Static* |
| *Follow mouse* | up to 10 Entity States a second, velocity set, dead reckoning *FPW*; a click or Esc ends with one at rest |
| rename, change type or force | an Entity State with the new marking / entity type / force |
| set key-value pairs | a Comment PDU, one variable datum per pair, value `key=value` in UTF-8 |
| clear all pairs | one Comment PDU without records |
| *Delete* | a last Entity State with appearance bit 23 (deactivated) |
| wait | every 5 s an Entity State per object, plus a Comment where it has pairs |

## Key-value pairs: a convention, not a standard

SISO-REF-010 has no datum id for "a key of your choosing" and no range for
free use. The sandbox puts every pair under one datum id, `900000` by
default (unassigned in SISO-REF-010 v37), with the text `key=value` as the
value. Bowire shows the value as raw bytes: the datum id alone says what a
value means and how it is encoded, so a receiver that does not know the id
cannot do better.

## Configuration

`appsettings.json`, section `Sandbox`: target (`239.1.2.3:3000`), TTL,
exercise / site / application id, heartbeat, follow rate, the datum id
above, `RemoteTimeoutSeconds` (unset: three heartbeats), the initial view,
the basemaps and which one to start with in a dark or light colour scheme
(`InitialBasemap`, Dark and Positron by default). Every setting can be overridden
on the command line, e.g. `--Sandbox:Target=192.168.1.255:3000`.

## Basemaps

OpenFreeMap (Dark, Positron, Liberty), OpenStreetMap, Esri World Imagery and
World Topo Map — online services without an API key, the same set as
Terracle. Without a network only *Blank* (a plain colour) works; objects and
DIS keep working either way.
