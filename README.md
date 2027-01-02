![StormKeeper](branding/stormkeeper-banner.png)

# StormKeeper for Plex Media Server

StormKeeper looks after Plex Media Server on Windows, on Linux and in Docker. It backs Plex up on a schedule while Plex keeps
running, and can give films in surround a stereo track with clear voices.

**[Download the Latest Version](https://github.com/Link1565v2/StormKeeper-Public/releases/latest)** · **[Get Started](#get-started)** · **[Read the Full Guide](docs/GUIDE.md)**

| On Windows, an app in the tray | On Linux and in Docker, a page in your browser |
|---|---|
| <img src="docs/screenshots/status.png" width="420" alt="The Windows app's Status tab: each kind of backup, when it last ran and when it runs next"> | <img src="docs/screenshots/status-linux.png" width="420" alt="The same Status tab as a web page, on Linux"> |

## What it does

| | Windows | Linux and Docker |
|---|---|---|
| **Backups** of everything, just the databases (libraries, watch history and playlists), or playlists as files. Old ones are cleared away only after a good new one. | Yes | Yes |
| **Stereo Sound** adds a stereo track with clear voices to films and episodes in surround, in the language you choose. Off until you turn it on. | Yes | Yes |
| **Restoring** a whole backup, the databases or chosen playlists | Yes | Yes |
| **Keep Plex Running** starts Plex again if it stops. Off until you turn it on. | Yes | Not yet |
| **Updating itself** | Yes | By hand |

> [!NOTE]
> StormKeeper is developed for Windows first. The Linux version has only been tested on Debian and Linux Mint, and in Docker on those and Windows 11.
> If anything goes wrong, on any system, please [report it](https://github.com/Link1565v2/StormKeeper-Public/issues).

## Which one do I need?

It goes by how Plex is running: installed with installed, Docker with Docker.

| Plex is… | Use |
|---|---|
| installed on Windows | [StormKeeper for Windows](#plex-installed-on-windows) |
| installed on Linux | [StormKeeper for Linux](#plex-installed-on-linux) |
| in Docker, on Linux or Windows | [StormKeeper's Docker version](#plex-in-docker) |

**Don't mix them.** The Docker version is only for a Plex that's in Docker too, also on Windows. If Plex is installed, install StormKeeper.

## Get started

### Plex installed on Windows

It needs 64-bit Windows 10 (version 1809 or later) or Windows 11.

1. **Download** `StormKeeperSetup.exe` from the [latest release](https://github.com/Link1565v2/StormKeeper-Public/releases/latest).
2. **Install it** on the computer Plex runs on. The setup isn't signed with a paid certificate, so Windows may warn you about it:
   if you got it from the link above, choose "More info", then "Run anyway". If Microsoft's
   [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) is missing, the setup offers to download it (60 MB) and
   install it, and Windows asks for permission.
3. **Open StormKeeper** from the tray, then carry on with [the first backup](#then-the-first-backup).

It runs while you're signed in to Windows. A backup missed while you're away runs when you're next back.

### Plex installed on Linux

It needs systemd and glibc (so not Alpine), and an x64 or ARM64 processor. On the server:

```sh
curl -LO https://github.com/Link1565v2/StormKeeper-Public/releases/latest/download/StormKeeper-linux-x64.tar.gz
tar xzf StormKeeper-linux-x64.tar.gz
sudo sh stormkeeper/install.sh
```

On ARM64, it's `StormKeeper-linux-arm64.tar.gz`. The installer finds Plex, asks where backups should go, and shows the page's address
and a code at its end. Open the page, choose a password with the code, then carry on with [the first backup](#then-the-first-backup).

[More about it on Linux](linux/README.md#plex-installed-on-the-machine)

### Plex in Docker

The image is `ghcr.io/link1565v2/stormkeeper`, for x64 and ARM64. Start its setup on Linux:

```sh
docker run --rm -it --stop-timeout 300 -p 8771:8770 -v /var/run/docker.sock:/var/run/docker.sock -v /:/host:ro ghcr.io/link1565v2/stormkeeper setup
```

or with Docker Desktop on Windows:

```powershell
docker run --rm -it --stop-timeout 300 -p 8771:8770 -v /var/run/docker.sock:/var/run/docker.sock ghcr.io/link1565v2/stormkeeper setup
```

Open port 8771 of that computer in a browser (`http://localhost:8771` on the computer itself) and enter the code it shows. It finds Plex's
container, asks where backups should go, and makes StormKeeper's container or gives you a Compose file. Then open StormKeeper on port
8770, choose a password, and carry on with [the first backup](#then-the-first-backup).

[More about it in Docker](linux/README.md#plex-in-docker), and [on Windows](linux/README.md#docker-desktop-on-windows)

### Then, the first backup

1. **Check where backups go**, in **Settings**: ideally on a different drive from Plex's. Look over the schedule, then press **Save**.
2. **Make one.** On the **Status** tab, press **Back Up Now** beside Databases, which is the quick one. After that, backups run by
   themselves.
3. **Turn on Stereo Sound, if you want it.** Try it on a single film first, from its tab. If you like it, tick "Do this every night"
   and press **Save**.
4. **To put a backup back,** pick it on the **Backups** tab and press **Restore…**. In Docker, that says how to do it from the setup page.
5. **On Windows,** Keep Plex Running is in the tray icon's menu.

**Keep your backup folder private:** backups include your Plex sign-in.

## Find out more

- [The full guide](docs/GUIDE.md): [backups](docs/GUIDE.md#backups), [restoring](docs/GUIDE.md#restoring),
  [Stereo Sound](docs/GUIDE.md#stereo-sound), [Keep Plex Running](docs/GUIDE.md#keep-plex-running), [updates](docs/GUIDE.md#updates) and
  [how it all behaves](docs/GUIDE.md#good-to-know)
- [StormKeeper on Linux and in Docker](linux/README.md): its installer, settings and permissions
- [Building it yourself](docs/GUIDE.md#building)

## Licence

[GNU Affero General Public License v3.0](LICENSE). The Windows setup and the Docker image also include FFmpeg, under
[a licence of its own](docs/GUIDE.md#licence). StormKeeper isn't made by, or connected with, Plex.
