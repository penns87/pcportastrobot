# Steam Controller (second generation)

The game reads Valve's second Steam Controller directly, over a USB cable, Bluetooth or its wireless
puck (USB IDs `28de:1302` to `28de:1305`). The first Steam Controller (2015) is not covered here.

| On the controller | In the game |
| --- | --- |
| Sticks, d-pad, A/B/X/Y, bumpers, triggers | The same DualSense controls (A is Cross, B is Circle, X is Square, Y is Triangle) |
| Gyroscope and accelerometer | DualSense motion sensors: tilting and shaking |
| Left and right touchpad | Left and right half of the DualSense touchpad |
| Pressing either touchpad | The DualSense touchpad button |
| Vibration motors | Vibration. The strength is on the Controller page |

It has no adaptive triggers, controller speaker or light bar.

The last 2% of a trigger's travel counts as pressed all the way, as the end of a DualSense trigger does.
The controller's full pull reaches the game one step short of full otherwise, and the soda can from the
Gatcha Lab then stayed in the closed claw after you crushed it: no menu opened until you closed the game.
Pull the right trigger all the way to crush the can, then let go to drop it.

## Setup

1. Turn the controller on before or during the game.
2. Leave **Preferred Controller** on Auto, or pick **Steam Controller (second generation)** on the
   Controller page.

## While Steam is running

Steam also turns the controller into a keyboard and mouse for any window that is not a Steam game (its
desktop layout). In this game B would pause, Y would jump and the right trigger would punch, so the game
ignores those copies while the Steam Controller is player 1.

- **Windows:** your real keyboard and mouse keep working.
- **Linux:** the game cannot tell them apart. Enter, Escape, Space, Tab, the arrow keys, Page Up, Page Down,
  Left Shift, Left Ctrl, Left Alt, the left Windows key and mouse clicks do nothing while the Steam
  Controller is player 1.

Another program, such as Steam, can also turn off the controller's motion sensors while the buttons keep
working. The game notices when the readings stop and turns the sensors on again, within about half a second.
`hybrid-run.err.log` in the `Logs` folder then says `motion readings stopped` and `motion readings are
back`. A line `shake of 2.0 g` there shows that a shake reached the game.

The game cannot stop what Steam does outside its window: the X button can open Steam's on-screen keyboard,
and the Steam button opens Steam. Close Steam before you play to avoid both.

If you add the game to Steam and start it from there, Steam shows the game a copy of the controller that
has no motion sensors. The game uses the real controller instead. If buttons act twice, turn off Steam
Input for the game in its Steam properties.

## Settings for problems

Set these as environment variables before you start the launcher.

| Variable | Effect |
| --- | --- |
| `ASTROHYBRID_STEAM_INPUT=1` | Use Steam's copy of the controller, with your Steam Input layout. Motion sensors do not work. |
| `ASTROHYBRID_STEAM_PAD_KEYS=1` | Do not ignore Steam's keyboard and mouse copies. |

On Linux your user needs access to the controller's `hidraw` device. Installing Steam normally sets this up.
