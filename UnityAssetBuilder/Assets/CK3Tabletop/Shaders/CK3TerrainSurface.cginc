#ifndef CK3_TERRAIN_SURFACE_INCLUDED
#define CK3_TERRAIN_SURFACE_INCLUDED

// Both the visible and light-space meshes must displace the same vertices.
// In particular, raising the ocean floor to Z=0 must precede projection.
float _WaterFlatten;
float _SeaLevel;
float _ElevationScale;
float _LandHeightPower;
float _SeaDepthScale;

float EvalTerrainHeightUnits(float h01)
{
    float land = saturate((h01 - _SeaLevel) / max(1.0 - _SeaLevel, 0.001));
    float depth = saturate((_SeaLevel - h01) / max(_SeaLevel, 0.001));
    return pow(land, _LandHeightPower) * _ElevationScale
         - depth * _SeaDepthScale * (1.0 - saturate(_WaterFlatten));
}
#endif
