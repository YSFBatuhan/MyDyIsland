# MyDyIsland

[Türkçe](README.tr.md)

A small island at the top of the Windows desktop. It shows the time, the song that is playing or a running timer. Move the mouse over it and it opens into notes, a calendar, music controls and a few other tools.

![The island in use](docs/tanitim.gif)

*The song, meetings and times shown are sample data.*

## What it does

- Saves what you type to today's note in your Obsidian vault, or in any folder. Tasks and headings work too.
- Sets reminders from plain sentences like `tomorrow at 9 gym`, in English or Turkish.
- Runs timers and Pomodoro.
- Shows your Google and Outlook calendars together in one month view.
- Controls whatever music is playing.
- Takes screenshots and records the screen, and sorts them into folders by app or game.
- Holds files for you, or sends them to your phone with a QR code.
- Opens your Android phone's screen on the desktop, by cable or Wi-Fi, using [scrcpy](https://github.com/Genymobile/scrcpy).
- Shows how long you spent in each app today.

It can float or sit against the top edge, in dark or white, glass or plain.

## Install

Download the zip from [Releases](https://github.com/YSFBatuhan/MyDyIsland/releases), extract it and run `MyDyIsland.exe`. It needs 64-bit Windows 10 (1809 or later) or Windows 11. There is nothing else to install.

The program is not signed, so Windows may warn you the first time. If you prefer, build it yourself.

| Shortcut | |
| --- | --- |
| `Ctrl+Alt+D` | Open or close the island |
| `Ctrl+Alt+F6` | Microphone off or on |
| `Ctrl+Alt+F7` | Screenshot |
| `Ctrl+Alt+F8` | Start or stop recording |

This is an early version and has been tried on very few computers so far. If something breaks, please open an issue.

## Privacy

There is no account and no tracking. The program goes online for two things: to read the calendars you connect, and to download scrcpy if you ask for the phone screen. Sending files to your phone stays on your own network, but it is plain HTTP, so use it on Wi-Fi you trust.

Calendar addresses are stored encrypted. App times stay on your computer and are deleted after seven days.

Mirroring needs USB or wireless debugging on the phone. Turn it off when you are done, because a computer you have allowed can control the phone.

## Build

With the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```
dotnet test Tests
dotnet publish App -c Release -o yayin
```

`Core` holds the logic and does not depend on Windows. `App` is the WPF window. Code comments are in Turkish.

## License

[MIT](LICENSE). Libraries are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Not affiliated with Apple, Google, Microsoft or Obsidian.
