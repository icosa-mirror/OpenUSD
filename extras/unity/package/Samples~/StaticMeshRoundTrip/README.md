# Static mesh round trip

1. Import this sample through Package Manager and attach `StaticMeshRoundTrip` to an empty GameObject.
2. Assign the render pipeline's material shader, for example `Standard` for Built-in or `Universal Render Pipeline/Lit` for URP.
3. Place a camera on the negative-Z side facing the origin and add a light as appropriate for the shader.
4. Enter Play Mode. The sample authors a quad through the native API, imports it as a Unity mesh, and exports the result to `icosa-mesh-roundtrip.usdz` under `Application.persistentDataPath`.

The imported mesh/materials are owned by the generated root. Destroying that root releases them. This sample uses an ordinary graphics player; the lower-level stage/data API is available to headless consumers.
