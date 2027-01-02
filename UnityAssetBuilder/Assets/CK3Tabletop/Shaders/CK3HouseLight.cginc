#ifndef CK3_HOUSE_LIGHT_INCLUDED
#define CK3_HOUSE_LIGHT_INCLUDED

// WorldBox uses -Z for height. Project onto Z=0 along the sun ray, so
// terrain displacement and the caster use exactly the same coordinates.
// xy: centre, z: inverse span, w: resolution in texels.
float4 _CK3HouseRegion;
// xy: sun.xy/sun.z, z: one texel in world units, w: zoom fade.
float4 _CK3HouseSun;

float2 CK3HouseUV(float3 position)
{
    float2 plane = position.xy - position.z * _CK3HouseSun.xy;
    return (plane - _CK3HouseRegion.xy) * _CK3HouseRegion.z + 0.5;
}

#ifndef CK3_HOUSE_CAST
Texture2D<float> _CK3HouseHeight;
SamplerState sampler_CK3HouseHeight;

float4 CK3HouseWeights(float f)
{
    // Compact, smooth kernel with a two-texel radius.
    float4 d = float4(-1.0, 0.0, 1.0, 2.0) - f;
    float4 w = saturate(1.0 - 0.25 * d * d);
    w *= w;
    return w / dot(w, 1.0);
}

// Gather a 2x2 block. Compare heights before filtering so an eave cannot
// interpolate with the background and create a false blocker at its edge.
float CK3BlockShadow(float2 corner, float2 offset, float2 slope, float bias,
                     float receiver, float2 wx, float2 wy)
{
    float4 heights = _CK3HouseHeight.GatherRed(sampler_CK3HouseHeight, corner / _CK3HouseRegion.w).wzxy;
    float4 plane = receiver + dot(offset, slope) + float4(0, slope.x, slope.y, slope.x + slope.y);
    float4 shade = smoothstep(bias, bias + _CK3HouseSun.z * 0.52, heights - plane);
    return dot(shade, wx.xyxy * wy.xxyy);
}

float CK3FilteredShadow(float2 uv, float3 position, float3 normal)
{
    float2 px = uv * _CK3HouseRegion.w - 0.5;
    float2 mid = floor(px);
    float2 f = px - mid;
    float4 wx = CK3HouseWeights(f.x);
    float4 wy = CK3HouseWeights(f.y);

    // Plane-correct receiver depth at each tap, including pitched roofs.
    // Never use texture normals to bias the geometry.
    float slope = normal.z + dot(normal.xy, _CK3HouseSun.xy);
    float2 gradient = normal.xy / (slope < 0 ? min(-0.16, slope) : max(0.16, slope));
    float unit = _CK3HouseSun.z;
    float bias = 0.009 + unit * 0.25;
    float2 step = gradient * unit;
    float2 delta = -1.0 - f;
    float h = -position.z;
    return CK3BlockShadow(mid, delta, step, bias, h, wx.xy, wy.xy)
         + CK3BlockShadow(mid + float2(2,0), delta + float2(2,0), step, bias, h, wx.zw, wy.xy)
         + CK3BlockShadow(mid + float2(0,2), delta + float2(0,2), step, bias, h, wx.xy, wy.zw)
         + CK3BlockShadow(mid + 2.0, delta + 2.0, step, bias, h, wx.zw, wy.zw);
}

float CK3HouseShadow(float3 position, float3 normal)
{
    float2 uv = CK3HouseUV(position);
    float2 edge = min(uv, 1.0 - uv);
    float fade = smoothstep(0.005, 0.075, min(edge.x, edge.y)) * _CK3HouseSun.w;
    float shadow = 0.0;
    UNITY_BRANCH
    if (fade > 0.0)
        shadow = CK3FilteredShadow(uv, position, normal) * fade;
    return shadow;
}
#endif
#endif
