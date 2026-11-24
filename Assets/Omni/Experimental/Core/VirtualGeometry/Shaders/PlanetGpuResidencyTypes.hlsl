#ifndef PLANET_GPU_RESIDENCY_TYPES_INCLUDED
#define PLANET_GPU_RESIDENCY_TYPES_INCLUDED
#include "PlanetGpuKey.hlsl"
struct PlanetGpuResidentEntry {PlanetGpuKey key;uint slot;uint generation;uint epoch;uint occupied;};
#endif
