# MeshAnvil StaticBatch

MeshAnvil StaticBatch is an MIT-licensed C# add-on for Godot 4.7+ .NET.
It combines compatible static mesh surfaces on a 4 m XZ grid by default.
Matching opaque, untextured materials can share a material through vertex albedo.

## Install and use

1. Copy `addons/meshanvil_static_batch/` into your Godot .NET project's `addons/` directory.
2. Build the C# project. Enable **MeshAnvil StaticBatch** in **Project Settings → Plugins**
   if you want the editor help menu.
3. Once the static geometry is in the scene tree, call the runtime API on its root.

```csharp
using MeshAnvil.StaticBatch;

var stats = StaticBatch.Merge(staticRoot, new StaticBatchOptions { Cell = 4 });
Godot.GD.Print(stats);
```

Batching replaces eligible leaf mesh nodes. Use `no_batch` metadata to preserve
nodes used by scripts, animations, or baked lightmaps. See the
[add-on guide](addons/meshanvil_static_batch/README.md) for material options.

## 480-prop reference benchmark

| Demo mode | Renderer draw calls | Change |
| --- | ---: | ---: |
| Original | 971 | Baseline |
| Spatial Batch Only (4 m) | 491 | −49.4% |

The published demo benchmark used 480 procedural props and four shadow-enabled
lights in Godot 4.7.2 .NET, Forward+ (Vulkan), at 1280×720. Each count is the
median of three frames. Original used a distinct mesh resource per prop.
Results vary with the scene, camera, lighting, and GPU.

## License and support

Source is available under the [MIT License](LICENSE). This is a free,
self-service source edition with no dedicated support. Maintenance covers
reproducible plugin defects on the stated Godot versions. One-to-one project
integration, older engine compatibility, and custom development are outside
its scope.
