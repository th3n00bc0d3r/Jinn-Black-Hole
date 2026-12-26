# Jinn Black Hole

Shut down Windows with style: a black hole opens on your desktop and swallows every icon, window and taskbar button, then the wallpaper, and then the PC turns off. Part of **Jinn Widgets**.

It works on pictures of your desktop. Nothing on the real desktop is moved or closed by the animation.

## Use

1. Download `JinnBlackHole-x.y.z.zip` from [Releases](https://github.com/th3n00bc0d3r/Jinn-Black-Hole/releases) and unpack it where you want to keep it.
2. Double-click `JinnBlackHole.exe` to play the animation only. It does **not** shut down.
3. To shut down with it, create a shortcut to the program and add `--shutdown` at the end of the shortcut's **Target**.

The program is not signed yet, so Windows may show "Windows protected your PC". Choose **More info**, then **Run anyway**.

| Option | What it does |
|---|---|
| none | Plays the animation, about 8 seconds |
| `--shutdown` | Asks first, plays the animation, then shuts down |
| `--shutdown --dry-run` | Goes through all the steps without shutting down |

Esc or a mouse click cancels while the animation plays. The shutdown is a normal one, not forced, so programs can still ask you to save.

Needs 64-bit Windows 10 or 11 and a graphics card with shader model 3. .NET is included.

## Known limits

- Tested on Windows 11 with one screen. Several screens are supported in the code but not tested yet.
- A partly covered widget that runs as administrator shows a plain patch where it was covered.
- The Start menu's power button does not use it.

## Build

Needs the .NET 10 SDK. `./build.ps1 -Version 1.0.0` puts the zip in `dist`. Pushing a tag such as `v1.0.0` builds and publishes a release.

## License

MIT
