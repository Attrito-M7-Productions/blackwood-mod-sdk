// Fake interiors ("interior mapping"): every side face of a box shows a row of rooms that seem to go back
// _RoomSize.z metres behind it. Each room picks one of four room cubemaps, a random turn (so any wall of the real
// room can be the back wall), a random mirror and its own light level. Top and bottom faces are dark.
// The cubemaps are LDR renders of Blackwood interiors, already exposed. The output undoes the camera's exposure, so a
// room looks the same however the view is exposed (Scene view, auto exposure, any look); _Intensity is plain brightness.
#ifndef BW_INTERIOR_INCLUDED
#define BW_INTERIOR_INCLUDED

float3 BwInteriorHash(float3 p)
{
    p = frac(p * float3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return frac((p.xxy + p.yxx) * p.zyx);
}

void BwInterior_float(float3 ObjPos, out float3 Out)
{
#if defined(SHADERGRAPH_PREVIEW)
    float3 camWS = _WorldSpaceCameraPos;
    float unexpose = 1;
#else
    float3 camWS = GetCurrentViewPosition();   // camera-relative when HDRP renders camera-relative, like the matrices
    float unexpose = GetInverseCurrentExposureMultiplier();
#endif
    float4x4 o2w = GetObjectToWorldMatrix();
    float4x4 w2o = GetWorldToObjectMatrix();
    float3 s = float3(length(o2w._m00_m10_m20), length(o2w._m01_m11_m21), length(o2w._m02_m12_m22));
    float3 camO = mul(w2o, float4(camWS, 1)).xyz;

    float3 p = ObjPos * s;          // metres from the box centre, box axes
    float3 c = camO * s;
    float3 h = 0.5 * s;
    float3 a = abs(p) / max(h, 1e-4);
    float3 d = p - c;               // view ray

    if (a.y >= a.x && a.y >= a.z) { Out = float3(0.01, 0.01, 0.01) * _Intensity * unexpose; return; }

    bool fx = a.x >= a.z;
    float n = fx ? (p.x >= 0 ? 1 : -1) : (p.z >= 0 ? 1 : -1);
    float3 U = fx ? float3(0, 0, -n) : float3(n, 0, 0);
    float3 W = fx ? float3(-n, 0, 0) : float3(0, 0, -n);
    float wu = fx ? s.z : s.x;
    float wv = s.y;
    float nu = max(1, round(wu / _RoomSize.x));
    float nv = max(1, round(wv / _RoomSize.y));
    float su = wu / nu, sv = wv / nv, sd = max(_RoomSize.z, 0.5);

    float2 f = float2((dot(p, U) + wu * 0.5) / su, (p.y + h.y) / sv);
    float2 cell = clamp(floor(f), 0, float2(nu, nv) - 1);
    float2 l = (f - cell) * 2 - 1;

    float3 dir = float3(dot(d, U) / (su * 0.5), d.y / (sv * 0.5), dot(d, W) / (sd * 0.5));
    dir = (abs(dir) < 1e-5) ? 1e-5 : dir;
    float3 o = float3(l, -1);
    float3 t3 = (sign(dir) - o) / dir;
    float t = min(min(t3.x, t3.y), t3.z);
    float3 hit = o + dir * t;

    float faceId = fx ? (n > 0 ? 1 : 2) : (n > 0 ? 3 : 4);
    float3 rnd = BwInteriorHash(float3(cell, faceId * 17.0 + dot(s, float3(1.7, 3.1, 2.3))));
    float3 rnd2 = BwInteriorHash(rnd * 91.7 + 3.1);

    // turn the room 0/90/180/270 degrees and maybe mirror it
    int turn = (int)floor(rnd.x * 4);
    float3 q = hit;
    if (turn == 1) q = float3(hit.z, hit.y, -hit.x);
    else if (turn == 2) q = float3(-hit.x, hit.y, -hit.z);
    else if (turn == 3) q = float3(-hit.z, hit.y, hit.x);
    if (rnd.y > 0.5) q.x = -q.x;

    float lod = clamp(log2(length(d) / 5.0), 0, 6);
    int pick = (int)floor(rnd.z * clamp(_RoomCount, 1, 4));
    float3 col;
    if (pick == 0)      col = SAMPLE_TEXTURECUBE_LOD(_Room0, sampler_Room0, q, lod).rgb;
    else if (pick == 1) col = SAMPLE_TEXTURECUBE_LOD(_Room1, sampler_Room1, q, lod).rgb;
    else if (pick == 2) col = SAMPLE_TEXTURECUBE_LOD(_Room2, sampler_Room2, q, lod).rgb;
    else                col = SAMPLE_TEXTURECUBE_LOD(_Room3, sampler_Room3, q, lod).rgb;

    float light = rnd2.x < _DarkRooms ? 0.12 : lerp(0.55, 1.15, rnd2.y);
    float3 tint = lerp(float3(1.0, 0.93, 0.82), float3(0.9, 0.97, 1.05), rnd2.z);
    // a little darker toward the back and the corners, like light falling off from the window
    float depth = saturate(hit.z * 0.5 + 0.5);
    float vignette = 1 - 0.35 * pow(saturate(max(abs(hit.x), abs(hit.y))), 6);
    Out = col * light * tint * lerp(1.0, 0.7, depth) * vignette * _Intensity * unexpose;
}

#endif
