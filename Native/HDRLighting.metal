#include <metal_stdlib>
using namespace metal;

struct RALHDRVertex { float4 position [[position]]; float2 uv; };
vertex RALHDRVertex RALHDRVertexMain(uint id [[vertex_id]])
{
    float2 uv=float2((id << 1) & 2, id & 2);
    return {float4(uv.x*2-1,1-uv.y*2,0,1),uv};
}

// Restore the part of the engine's floating-point lighting that cannot pass
// through its normalized byte vertex colors. This uses the real light grid,
// never screen luminance or an inverse tone-map of the completed SDR image.
fragment float4 RALHDRWorldMain(RALHDRVertex in [[stage_in]],
    texture2d<float> scene [[texture(0)]], texture2d<float> light [[texture(1)]],
    sampler sceneSampler [[sampler(0)]], sampler lightSampler [[sampler(1)]],
    constant float4 &gridUV [[buffer(0)]])
{
    float4 color=scene.sample(sceneSampler,in.uv);
    float3 raw=max(light.sample(lightSampler,gridUV.xy+in.uv*gridUV.zw).rgb,0.0f);
    // The material was multiplied by min(raw,1) by the legacy renderer.
    // Multiplying by raw/min(raw,1) recovers unclamped light without changing
    // sub-white light, black, material colors, or alpha.
    color.rgb*=max(raw,1.0f);
    return color;
}

fragment float4 RALHDRPresentMain(RALHDRVertex in [[stage_in]],
    texture2d<float> scene [[texture(0)]], sampler sceneSampler [[sampler(0)]],
    constant float4 &display [[buffer(0)]])
{
    float3 encoded=max(scene.sample(sceneSampler,in.uv).rgb,0.0f);
    float3 linear=select(encoded/12.92f,pow((encoded+0.055f)/1.055f,float3(2.4f)),encoded>0.04045f);
    float peak=max(linear.r,max(linear.g,linear.b));
    float headroom=max(display.x,1.0f);
    if(peak>1.0f)
    {
        float range=headroom-1.0f;
        float mapped=range>0.001f ? 1.0f+range*(1.0f-exp(-(peak-1.0f)/range)) : 1.0f;
        linear*=mapped/peak;
    }
    return float4(linear,1);
}
