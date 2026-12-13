# MeshAnvil StaticBatch — Free

MeshAnvil StaticBatch groups compatible static mesh surfaces by material and by a 4 m XZ grid in Godot 4.7+ .NET. Matching opaque, untextured standard materials can share a material with vertex albedo. This add-on contains the C# source and needs only Godot .NET and its .NET SDK.

Copy this directory into your project's `addons/` folder and build the C# project. Enable **MeshAnvil StaticBatch** under **Project Settings → Plugins** for the editor help menu. Call the runtime API after your static geometry is in the scene tree.

```csharp
using MeshAnvil.StaticBatch;

var stats = StaticBatch.Merge(staticRoot, new StaticBatchOptions { Cell = 4 });
Godot.GD.Print(stats);
```

The operation replaces eligible leaf mesh nodes. Add `no_batch` metadata to a node or subtree to keep its original nodes, including when a script, animation, or baked lightmap depends on them. The default material rules keep local triplanar projection and unsupported rendering modes on the source nodes. Use `FlattenPlainColors = false` to retain original albedo materials.

**License** · MIT. See `LICENSE`.

**Support** · This is a self-service source edition. Maintenance covers reproducible plugin defects on the stated engine versions. One-to-one project integration, compatibility with older versions, and custom development are outside its scope.
