#ifndef CK3_TERRAIN_LIGHT_INCLUDED
#define CK3_TERRAIN_LIGHT_INCLUDED

// XY = sun.xy/sun.z, Z = height datum, W = visibility before paper transition.
float4 _CK3TerrainRay;
// World size and reciprocal projected span, padded for summits at the map edge.
float4 _CK3TerrainArea;

float2 CK3TerrainUV(float3 position)
{
    float2 projected = position.xy + (_CK3TerrainRay.z - position.z) * _CK3TerrainRay.xy;
    return (projected - _CK3TerrainArea.xy * 0.5) * _CK3TerrainArea.zw + 0.5;
}

#ifndef CK3_CAST_TERRAIN
Texture2D<float> _CK3RidgeHeights;
SamplerState sampler_CK3RidgeHeights;
// Atlas resolution in texels and the size of a texel in world units.
float4 _CK3RidgeGrid;

float3 CK3SunDirection(float3 localSun)
{
    // Props in the original bundle have a fixed eastern sun even in the
    // western theme. Only override that direction in the WorldBox 3D view.
    float3 dir = (_CK3TerrainArea.z > 0) ? float3(-_CK3TerrainRay.xy, -1) : localSun;
    return normalize(dir);
}

float CK3RidgeShadow(float3 position, float3 planeNormal)
{
    float amount = 0;
    UNITY_BRANCH
    if (_CK3TerrainRay.w > 0)
    {
        float2 pixel = CK3TerrainUV(position) * _CK3RidgeGrid.xy - 0.5;
        float2 f = frac(pixel);
        float2 uv = (floor(pixel) + 1.0) / _CK3RidgeGrid.xy;
        float4 peaks = _CK3RidgeHeights.GatherRed(sampler_CK3RidgeHeights, uv).wzxy;

        // Use the receiver plane rather than the bump texture. Reconstruct
        // each of the four heights before filtering to avoid hillside stripes.
        float slope = planeNormal.z + dot(planeNormal.xy, _CK3TerrainRay.xy);
        float2 grad = planeNormal.xy / (slope < 0 ? min(-0.22, slope) : max(0.22, slope));
        float2 dh = grad * _CK3RidgeGrid.zw;
        float height = _CK3TerrainRay.z - position.z;
        float4 plane = height - dot(dh, f) + float4(0, dh.x, dh.y, dh.x + dh.y);
        float bias = 0.06 + 0.12 * max(_CK3RidgeGrid.z, _CK3RidgeGrid.w);
        float4 taps = smoothstep(bias, bias + 0.64, peaks - plane);
        float2 rows = lerp(taps.xz, taps.yw, f.x);
        amount = lerp(rows.x, rows.y, f.y) * _CK3TerrainRay.w;
    }
    return amount;
}
#endif
#endif
