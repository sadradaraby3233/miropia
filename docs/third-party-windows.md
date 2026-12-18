# Third-party components in the Windows client

Miropia's code is GPLv3 only. Each third-party component retains its own terms.
The installer includes third-party license files from the restored packages and
the SDL2 and OpenAL Soft notices. NuGet package versions used in the build are in the committed
project files. These are the upstream sources for the Windows client:

| Component | Source |
|---|---|
| SDL2 2.32.10 | [Vendored source, DLL and notices](../third_party/sdl2/README.md); [official SDL release](https://github.com/libsdl-org/SDL/releases/tag/release-2.32.10) |
| Refractor / Prism and native components | [Refractor source](https://github.com/trypsynth/refractor); see the packaged third-party notices for dependencies and their sources |
| JoltPhysicsSharp / JoltPhysics.Native | [JoltPhysicsSharp](https://github.com/amerkoleci/JoltPhysicsSharp), [Jolt C bindings](https://github.com/amerkoleci/joltc), [Jolt Physics](https://github.com/jrouwe/JoltPhysics) |
| LiteNetLib | [LiteNetLib](https://github.com/RevenantX/LiteNetLib) |
| NVorbis | [NVorbis](https://github.com/NVorbis/NVorbis) |
| NAudio.Core | [NAudio](https://github.com/naudio/NAudio) |
| OpenAL Soft 1.25.2 | [Vendored source, DLL and license](../third_party/openal-soft/README-OPENAL.txt); [official OpenAL Soft release](https://github.com/kcat/openal-soft/releases/tag/1.25.2) |
| .NET runtime | [.NET runtime source](https://github.com/dotnet/runtime); its exact serviced version is named in the installed notices folder |

Game sounds retain their separate terms in `LICENSE-SOUNDS`.
