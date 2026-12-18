# Third-party components in the Windows client

Miropia's code is GPLv3 only. Each third-party component retains its own terms.
The installer includes third-party license files from the restored packages and
`README-SDL.txt`. NuGet package versions used in the build are in the committed
project files. These are the upstream sources for the Windows client:

| Component | Source |
|---|---|
| SDL2 2.32.10 | [SDL release, source and Windows library](https://github.com/libsdl-org/SDL/releases/tag/release-2.32.10) |
| Refractor / Prism and native components | [Refractor source](https://github.com/trypsynth/refractor); see the packaged third-party notices for dependencies and their sources |
| JoltPhysicsSharp / JoltPhysics.Native | [JoltPhysicsSharp](https://github.com/amerkoleci/JoltPhysicsSharp), [Jolt C bindings](https://github.com/amerkoleci/joltc), [Jolt Physics](https://github.com/jrouwe/JoltPhysics) |
| LiteNetLib | [LiteNetLib](https://github.com/RevenantX/LiteNetLib) |
| NVorbis | [NVorbis](https://github.com/NVorbis/NVorbis) |
| NAudio.Core | [NAudio](https://github.com/naudio/NAudio) |
| FmodAudio | [MIT-licensed managed wrapper](https://github.com/sunkin351/FmodAudio); the proprietary FMOD runtime is not shipped or required |
| .NET runtime | [.NET runtime source](https://github.com/dotnet/runtime); its exact serviced version is named in the installed notices folder |

Game sounds retain their separate terms in `LICENSE-SOUNDS`.
