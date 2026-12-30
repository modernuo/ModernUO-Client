<p align="center"><img src="branding/muoc-stacked.svg" alt="ModernUO Client" width="360"></p>

An open source client for Ultima Online, made to go with the [ModernUO](https://github.com/modernuo/ModernUO) server.

[Website](https://modernuo.com) · [Report a problem](https://github.com/modernuo/ModernUO-Client/issues)

[![Discord](https://img.shields.io/discord/751317910504603701?logo=discord&style=social)](https://muo.gg/discord)

> [!CAUTION]
> **This client is not released yet. Until the first release, the git history of this repository may be rewritten, and you may have to clone it again.**
>
> **Community testing is welcome!** There are no downloads yet, but building it takes only a few commands. Start with the [testing guide](docs/testing/README.md), then pick from the [test scenarios](docs/testing/scenarios.md) and the [settings to try](docs/testing/switches.md).

## What is different

- **Its own asset pack.** You convert your Ultima Online files once. The client then reads only the pack, and several clients can share it.
- **Two renderers.** One draws the world on the graphics card through Vulkan. The other, called Compatibility, is for computers where that does not work.
- **Our own window, sound and graphics code**, on SDL3. It is off by default and will replace the FNA library when it has been tested enough.
- **.NET 11**, compiled to a native program.

Plugins such as Razor do not work with this client. A new plugin system is planned.

## Systems

| System | State |
|---|---|
| Windows, 64-bit Intel or AMD | Developed and tested here |
| Linux, 64-bit Intel or AMD | Builds. Needs testers |
| macOS, Apple silicon | Builds. Needs testers |

32-bit systems and Intel Macs are not supported.

## Get started

You need Git, the .NET 11 SDK, your own legal copy of the classic client (4.0.11c or later) and an account on a shard that allows custom clients.

```
git clone --recursive https://github.com/modernuo/ModernUO-Client.git
```

The [testing guide](docs/testing/README.md) goes on from there: building on each system, converting your files and connecting.

## Help us test

Anyone can test, and reports from hardware we do not have help most: AMD and Intel graphics, Linux with a real screen, Macs, and laptops with two graphics chips.

- [Testing guide](docs/testing/README.md): set up the client and report what you find
- [Scenarios](docs/testing/scenarios.md): short tests to do in the game
- [Switches](docs/testing/switches.md): new features you can turn on

## Work on the code

The [developer documentation](docs/dev/README.md) has a page for each part of the client. Start with the [runbook](docs/dev/runbook.md).

## Legal

The client is released under the [BSD 2-Clause License](LICENSE.md). Code from other projects is listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

This project contains no game files. The official Ultima Online servers do not allow custom clients: do not connect to them with this one. We take no responsibility for how you use it.

Ultima Online is a trademark of Electronic Arts Inc. This project is not connected with Electronic Arts.

---

**Thank you.** This client is built on [ClassicUO](https://github.com/ClassicUO/ClassicUO) ([website](https://www.classicuo.eu/)). Our thanks go to its author [Karasho](https://github.com/andreakarasho), to everyone who [contributed](https://github.com/ClassicUO/ClassicUO/graphs/contributors) to it, and to the Ultima Online community. ClassicUO in turn learned from [OrionUO](https://github.com/hotride/orionuo), [UltimaXNA](https://github.com/ZaneDubya/UltimaXNA), [ServUO](https://github.com/servuo/servuo) and Razor.
