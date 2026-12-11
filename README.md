# Claude Cowork Discord Rich Presence

A meme Discord status with a token counter that never stops going up.

```
Competing in Cowork
Claude Cowork
1,234,567 tokens consumed
▰▰▰▰▰▱▱▱▱▱ 48% of weekly limit
[ Introducing Fable 6 ]
```

Just for fun. Not affiliated with Anthropic or Discord.

## Install

1. Download **[ClaudeCoworkRPC.exe](https://github.com/fish-aimf/claude-cowork-discord-rich-presence/raw/main/release/ClaudeCoworkRPC.exe)**.
2. Run it. If Windows says "Windows protected your PC", click **More info → Run anyway**. The app isn't code-signed, which is why Windows warns about it.
3. Open the **Discord desktop app** and turn on **Settings → Activity Privacy → Share your detected activities**.

Your status shows up within a few seconds. Windows only.

## Use

Right-click the **green bar-chart icon** in the system tray to:

- set the token count and how fast it goes up
- set the weekly limit %. When it reaches 100%, the limit grows and the % starts over
- change the text, images and activity type
- edit the buttons. Separate labels with `|` and they take turns
- start it with Windows, or **Reset to defaults**

Settings are stored in `%APPDATA%\ClaudeCoworkRPC\settings.ini`.

## Why it's safe

- **Open source.** All the code is one C# file in [`src/`](src/ClaudeCoworkRPC.cs).
- **No internet access.** It only talks to the Discord app on your own PC, through Discord's local Rich Presence connection.
- **No logins.** It never asks for or reads accounts, tokens or passwords, and it has no tracking.
- **No admin rights.** The only things it writes are its settings file and, if you turn it on, a "start with Windows" entry.
- **Build it yourself if you'd rather not trust the EXE.** Run `powershell -ExecutionPolicy Bypass -File build.ps1`. It uses the C# compiler that comes with Windows, so you don't need to download anything.
