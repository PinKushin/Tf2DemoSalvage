# The sky menu's list, and the sky `svc_ServerInfo` names (2026-12-27)

Both with the `skies` probe, Release, on `fix/b1066-server-info-sky`, today's TF2 installed, other builds running on the machine.

## How long the list takes

`dotnet run --project tools/Tf2DemoSalvage.Probe -c Release -- skies` makes the list five times over in one process and prints:

    listed in 14.1, 4.4, 3.9, 3.9, 4.2 ms

The first is what a watcher waits for the first time the menu opens.

## Which sky real demos name

`skies <demo>` for one committed demo of each era:

| demo | the map's | `svc_ServerInfo` | `sv_skyname` sent |
|---|---|---|---|
| `tf2-2007-build3258-spec-pov-cp_granary` | `sky_granary_01` | `sky_granary_01` | none (0 `net_SetConVar`) |
| `tf2-2009-build3862-spec-pov-cp_granary` | `sky_granary_01` | `sky_granary_01` | none (3) |
| `tf2-2011-build4604-spec-pov-cp_granary` | `sky_granary_01` | `sky_granary_01` | none (29) |
| `tf2-2013-build1729296-spec-stv-cp_granary` | `sky_granary_01` | `sky_granary_01` | `sky_granary_01`, in the signon (28) |
| `tf2-live-build11138802-spec-pov-cp_granary` | `sky_granary_01` | `sky_granary_01` | none (4) |
