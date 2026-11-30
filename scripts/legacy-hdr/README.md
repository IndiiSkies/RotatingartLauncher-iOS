# Legacy HDR lighting

This extension preserves the archived XR engine, full image/font streaming and
warning-only IL fallback. It adds a cropped FP16 copy of the engine's raw light
grid before `DrawInterface`, an FP16 world output buffer, and extended-linear
Metal presentation on displays with EDR headroom. The HUD is drawn afterward at
SDR reference white. Black stays zero. Presentation rolls off highlights to the
display's current headroom, including when available headroom drops to one.

Legacy's normalized vertex colors clamp light to one before material modulation.
The world pass restores the lost light factor using the **unclamped engine grid**,
`raw / min(raw, 1)`, in a floating-point target. It does not infer light from
image brightness or expand every bright pixel. Authored textures remain SDR;
custom mod effects that do not contribute to the engine lighting grid do not
automatically acquire additional HDR emission.

Automatic uses runtime display capability, Metal swapchain support and FP16
target support; Off uses the SDR path. The shader test executes the actual Metal
programs offscreen and checks black, sub-white light, above-white light, reference
white and headroom loss. The C# fixture executes the generated light-copy IL.

```sh
dotnet build scripts/test-legacy-probe/fixture -c Release
dotnet run --project scripts/prepare-tmodloader -c Release -- --legacy-hdr scripts/test-legacy-probe/fixture/bin/Release/net10.0/Fixture.dll scripts/test-legacy-probe/fixture/bin/Release/net10.0 /tmp/hdr-fixture.dll
dotnet run --project scripts/test-legacy-hdr -c Release -- /tmp/hdr-fixture.dll
clang -fobjc-arc -framework Foundation -framework Metal scripts/test-legacy-hdr/metal-test.m -o /tmp/hdr-metal-test
/tmp/hdr-metal-test Native/HDRLighting.metal
```

The user-confirmed independent tile vertex/index buffers must accompany this
extension. The frozen build-43 IPA remains immutable. Package with the approved
game and runtime hashes; verify unchanged graphics/audio and <=300,000,000 bytes.
