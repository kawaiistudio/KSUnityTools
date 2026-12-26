// Kawaii Studio - Touch & Folds: the code KS Unity Tools adds to the shader an avatar already uses.
//
// It is included at the END of every program of the patched copy, after the shader's own code, and only the generated
// entry points (ks_tf_vert / ks_tf_frag, written by KSShaderPatcher) call it. Nothing of the original shader is changed.
//
//  Touch: VRChat's Material Contacts (SDK 3.10.6) write the world transform of the contact senders near the avatar to
//         _VRChatContact_*. The surface goes in exactly as deep as the finger does, with a soft edge, and lights up.
//  Folds: the same contacts carry the bones. A joint that bends creases the inner side, along lines that fan out of
//         the joint, and the surface normal follows. Everything is computed from the pose, for every viewer: no
//         animator, no synced parameter.
#ifndef KS_TOUCH_FOLDS_INCLUDED
#define KS_TOUCH_FOLDS_INCLUDED

#include "UnityShaderVariables.cginc"

#define KSTF_SELF 8

#define KSTF_CONTACT(name) uniform float4x4 _VRChatContact_Transforms_##name[9]; uniform float4 _VRChatContact_Data_##name[9];
KSTF_CONTACT(KSTouchTorso)
KSTF_CONTACT(KSTouchHead)
KSTF_CONTACT(KSTouchArmL)
KSTF_CONTACT(KSTouchArmR)
KSTF_CONTACT(KSTouchLegL)
KSTF_CONTACT(KSTouchLegR)
// The avatar's own two hands, each in its own contact: a hand never answers itself, and that must not depend on the player
// number, which the receiver may read before the player has one.
KSTF_CONTACT(KSTouchOwnL)
KSTF_CONTACT(KSTouchOwnR)
KSTF_CONTACT(KSFoldLower)
KSTF_CONTACT(KSFoldUpper)

uniform float _KSTF_Touch, _KSTF_Depth, _KSTF_Radius, _KSTF_Bulge, _KSTF_Elastic, _KSTF_Finger, _KSTF_Palm, _KSTF_RestScale;
uniform float4 _KSTF_Glow, _KSTF_Tint;
// the avatar's own hands, which are known: x = radius of the palm, y = half its length, z = radius of a finger. OwnFinger: which way
// the last bone of a finger points, and how long the contact is behind its tip.
uniform float4 _KSTF_Own, _KSTF_OwnFinger;
uniform float _KSTF_GlowSize, _KSTF_Thick, _KSTF_Lift, _KSTF_Premul;
uniform float _KSTF_Fold, _KSTF_FoldDensity, _KSTF_FoldWidth, _KSTF_FoldSpread, _KSTF_FoldBreak, _KSTF_FoldShade;
// joints: xyz = pivot, w = limb radius; xyz = direction of the child limb. Avatar space, rest pose, metres.
// 0 shoulder L  1 shoulder R  2 elbow L  3 elbow R  4 hip L  5 hip R  6 knee L  7 knee R  8 spine
uniform float4 _KSTF_P0, _KSTF_P1, _KSTF_P2, _KSTF_P3, _KSTF_P4, _KSTF_P5, _KSTF_P6, _KSTF_P7, _KSTF_P8;
uniform float4 _KSTF_A0, _KSTF_A1, _KSTF_A2, _KSTF_A3, _KSTF_A4, _KSTF_A5, _KSTF_A6, _KSTF_A7, _KSTF_A8;

// rest position of the hips and chest contacts, for the avatars KS Anti-Rip protects
uniform float4 _KSTF_PH, _KSTF_PC;

// ------------------------------------------------------------------------------------------------ vertex data

// rest = xyz rest position, w = touch mask + self mask. belong = the joints the vertex can fold with.
void ksUnpack2(float v, out float a, out float b) { float i = floor(v); a = i / 255.0; b = saturate((v - i) * 1.0101010); }

// the same with ten bits for the first: how much a vertex follows two bones
void ksUnpack2k(float v, out float a, out float b) { float i = floor(v); a = i / 1023.0; b = saturate((v - i) * 1.0101010); }

float3 ksSafeNorm(float3 v) { return v * rsqrt(max(dot(v, v), 1e-12)); }

// ------------------------------------------------------------------------------------------------ touch

// pull: how far stretched skin is drawn towards the finger, along the surface
struct KsTouch { float depth; float3 grad; float3 pull; float glow; };

// One contact receiver: the senders near it, against one vertex. amount: how much this vertex answers them.
// own: the sizes of the avatar's own hands, 1, or the ones hands usually have, 0
#define KSTF_TOUCH_ZONE(name, amount, own) { \
    int ksn = min(asint(_VRChatContact_Data_##name[KSTF_SELF].y), 8); \
    [loop] for (int ksi = 0; ksi < ksn; ksi++) { \
        float4 ksd = _VRChatContact_Data_##name[ksi]; \
        ksTouchOne(P, N, _VRChatContact_Transforms_##name[ksi], asuint(ksd.y), mask * (amount), thick, scale, own, t); } }

// thick: how much of the body there is under this point, 0..1 of _KSTF_Thick; 1 is a lot
void ksTouchOne(float3 P, float3 N, float4x4 M, uint tags, float mask, float thick, float scale, bool own, inout KsTouch t)
{
    // The contact says where it is and how its bone is turned, not how big it is. The two shapes of a hand are told by their tag.
    // A palm is a capsule round its middle. A finger is not: VRChat gives the end of the capsule, at the tip of the finger. What
    // is behind it is only known for the avatar's own fingers, for the bones of others may point any way.
    bool palm = (tags & 1u) != 0u;
    float r = own ? (palm ? _KSTF_Own.x : _KSTF_Own.z) * scale : palm ? _KSTF_Palm : _KSTF_Finger;
    float from = own ? (palm ? -_KSTF_Own.y : -_KSTF_OwnFinger.w) * scale : palm ? -_KSTF_Palm : 0.0;
    float to = palm ? -from : 0.0;
    float3 C = M._m03_m13_m23;
    float3 ax = ksSafeNorm(own && !palm ? mul((float3x3)M, _KSTF_OwnFinger.xyz) : M._m01_m11_m21);
    float3 D = C + ax * clamp(dot(P - C, ax), from, to) - P;
    float R = max(_KSTF_Radius * scale, 1e-4);
    float reach = r + 3.0 * R;
    if (mask <= 0.001 || dot(D, D) > reach * reach) return;

    float h = dot(D, N);                    // how far above the surface the finger's axis is
    float3 lat = D - N * h;                 // and how far to the side
    // How deep its skin is under the surface. A body is round: seen from the side of an arm, a finger that is still in the air is
    // already below the plane of the skin there. So the skin is taken as a ball, as wide as what is under it.
    float round_ = lerp(max(thick * _KSTF_Thick * 0.62, 0.004), _KSTF_Thick * 0.62, smoothstep(0.85, 1.0, thick)) * scale;
    float pen = r + round_ - length(D + N * round_);
    if (pen <= 0.0) return;
    float dm = max(_KSTF_Depth * scale, 1e-5);
    // The two sides of a hand or an ear are close: only the one the finger's middle is nearer to answers, and it never goes
    // in as far as the other one.
    float most = 8.0 * max(dm, 0.008 * scale);
    float T = min(thick * _KSTF_Thick * scale + smoothstep(0.85, 1.0, thick) * most, most);
    float middle = dot(C + ax * ((from + to) * 0.5) - P, N);
    // of a finger that is only a tip, the middle is the tip: it goes in further
    float through = to - from > 1e-5 ? 1.0 - smoothstep(T * 0.12, T * 0.55, -middle) : 1.0 - smoothstep(T * 0.3, T * 0.7, -middle);
    dm = min(dm, T * 0.45);
    // a finger pointing at the skin crosses it: what counts then is how far its tip is
    float across = saturate(pen / r);
    float tip = lerp(pen, max(pen, r - middle + (to - from) * 0.5 * abs(dot(ax, N))), across * across);
    float under = max(-h, 0.0);              // round a limb, the finger is further behind the surface: that is further away too
    float s = (dot(lat, lat) + under * under) / (R * R);
    float A = dm * (1.0 - exp(-tip / dm));
    // soft flesh only gives way under the finger and rises next to it; elastic skin is stretched like a sheet: it comes along
    // from much further, without rising
    float q = 1.0 / (1.0 + s), wide = max(q * q - 0.01, 0.0), near = exp(-s);
    float prof = lerp(near, wide, _KSTF_Elastic), slope = lerp(near, 2.0 * q * q * q, _KSTF_Elastic);     // slope: -d prof / d s
    float rise = _KSTF_Bulge * (1.0 - _KSTF_Elastic);
    float on = through * mask, depth = A * (1.0 - rise * s) * prof * on;
    if (abs(depth) > abs(t.depth))
    {
        t.depth = depth;
        t.grad = lat * (2.0 * A * (rise * prof + (1.0 - rise * s) * slope) * on / (R * R));
        t.pull = lat * (0.38 * _KSTF_Elastic * prof * on * saturate(A / dm));
    }
    float gs = max(_KSTF_GlowSize, 0.05);
    float g = saturate(pen / (dm * 0.6)) * exp(-s / (gs * gs)) * through * mask;
    t.glow = max(t.glow, g);
}

// Everything that touches the avatar, against one point of its surface as it is without the touch. own: how much this point
// answers the avatar's own left and right hands, 0 for the hand itself.
KsTouch ksTouchAt(float3 P, float3 N, float mask, float2 own, float thick)
{
    KsTouch t; t.depth = 0.0; t.grad = 0.0; t.pull = 0.0; t.glow = 0.0;
    [branch] if (mask > 0.001)
    {
        // the avatar may be scaled in game: the receiver is one of its bones, so its size says by how much
        float scale;
#define KSTF_ZONE(name, amount, own) [branch] if (asint(_VRChatContact_Data_##name[KSTF_SELF].y) > 0) { \
            scale = length(_VRChatContact_Transforms_##name[KSTF_SELF]._m00_m10_m20) / max(_KSTF_RestScale, 1e-6); KSTF_TOUCH_ZONE(name, amount, own) }
        KSTF_ZONE(KSTouchTorso, 1.0, false)
        KSTF_ZONE(KSTouchHead, 1.0, false)
        KSTF_ZONE(KSTouchArmL, 1.0, false)
        KSTF_ZONE(KSTouchArmR, 1.0, false)
        KSTF_ZONE(KSTouchLegL, 1.0, false)
        KSTF_ZONE(KSTouchLegR, 1.0, false)
        KSTF_ZONE(KSTouchOwnL, own.x, true)
        KSTF_ZONE(KSTouchOwnR, own.y, true)
    }
    return t;
}

// ------------------------------------------------------------------------------------------------ folds

struct KsBones { float3x3 hips, chest, armU[2], armL[2], legU[2], legL[2]; bool lower, upper; };
struct KsPlaces { float3 armU, armL, legU, legL; };

float3x3 ksRot(float4x4 m) { return transpose(float3x3(ksSafeNorm(m._m00_m10_m20), ksSafeNorm(m._m01_m11_m21), ksSafeNorm(m._m02_m12_m22))); }

// every bone contact carries its own tag, so its place in the list does not matter
KsBones ksReadBones()
{
    KsBones b = (KsBones)0;
    int nl = min(asint(_VRChatContact_Data_KSFoldLower[KSTF_SELF].y), 8);
    int nu = min(asint(_VRChatContact_Data_KSFoldUpper[KSTF_SELF].y), 8);
    int fl = 0, fu = 0;
    [loop] for (int i = 0; i < nl; i++)
    {
        uint t = asuint(_VRChatContact_Data_KSFoldLower[i].y);
        float3x3 m = ksRot(_VRChatContact_Transforms_KSFoldLower[i]);
        if (t & 1u) { b.legU[0] = m; fl++; } else if (t & 2u) { b.legU[1] = m; fl++; }
        else if (t & 4u) { b.legL[0] = m; fl++; } else if (t & 8u) { b.legL[1] = m; fl++; }
    }
    [loop] for (int k = 0; k < nu; k++)
    {
        uint t = asuint(_VRChatContact_Data_KSFoldUpper[k].y);
        float3x3 m = ksRot(_VRChatContact_Transforms_KSFoldUpper[k]);
        if (t & 1u) { b.armU[0] = m; fu++; } else if (t & 2u) { b.armU[1] = m; fu++; }
        else if (t & 4u) { b.armL[0] = m; fu++; } else if (t & 8u) { b.armL[1] = m; fu++; }
    }
    b.hips = ksRot(_VRChatContact_Transforms_KSFoldLower[KSTF_SELF]);
    b.chest = ksRot(_VRChatContact_Transforms_KSFoldUpper[KSTF_SELF]);
    b.lower = fl >= 4;
    b.upper = fu >= 4;
    return b;
}

// how much joint (pivot P, limb direction A) is bent, and towards where, in the rest space of its parent bone
void ksBend(float3x3 parent, float3x3 child, float3 a, out float3 dir, out float angle)
{
    float3 now = mul(mul(child, a), parent);                 // parent^T * child * a
    float c = clamp(dot(now, a), -1.0, 1.0);
    dir = now - a * c;
    float len = length(dir);
    dir = len > 1e-4 ? dir / len : 0.0;
    angle = atan2(len, c);
}

// Where the bones of one side are, for ksUnskin.
KsPlaces ksReadPlaces(int side)
{
    KsPlaces p = (KsPlaces)0;
    uint upperBit = side ? 2u : 1u, lowerBit = side ? 8u : 4u;
    [loop] for (int i = 0; i < 4; i++)
    {
        uint l = asuint(_VRChatContact_Data_KSFoldLower[i].y), u = asuint(_VRChatContact_Data_KSFoldUpper[i].y);
        float3 lp = _VRChatContact_Transforms_KSFoldLower[i]._m03_m13_m23, up = _VRChatContact_Transforms_KSFoldUpper[i]._m03_m13_m23;
        if (l & upperBit) p.legU = lp; else if (l & lowerBit) p.legL = lp;
        if (u & upperBit) p.armU = up; else if (u & lowerBit) p.armL = up;
    }
    return p;
}

// Where a vertex stands in the rest pose, found back from where it is now and the bones it follows. An avatar KS Anti-Rip
// protects carries no rest position: it would give the shape away. Its mesh only says which bones a vertex follows, which
// any skinned mesh says anyway.
float3 ksUnskin(float3 P, float3 packed, int side, KsBones b)
{
    float hips, chest, armU, armL, legU, legL;
    ksUnpack2k(packed.x, hips, chest);
    ksUnpack2k(packed.y, armU, armL);
    ksUnpack2k(packed.z, legU, legL);
    float s = length(_VRChatContact_Transforms_KSFoldLower[KSTF_SELF]._m00_m10_m20), total = max(hips + chest + armU + armL + legU + legL, 1e-4);
    KsPlaces at = ksReadPlaces(side);
    float3x3 A = 0.0; float3 T = 0.0;
#define KSTF_FOLLOW(w, rot, place, pivot) { float3x3 m = (w * s / total) * rot; A += m; T += (w / total) * place - mul(m, pivot); }
    KSTF_FOLLOW(hips, b.hips, _VRChatContact_Transforms_KSFoldLower[KSTF_SELF]._m03_m13_m23, _KSTF_PH.xyz)
    KSTF_FOLLOW(chest, b.chest, _VRChatContact_Transforms_KSFoldUpper[KSTF_SELF]._m03_m13_m23, _KSTF_PC.xyz)
    KSTF_FOLLOW(armU, (side ? b.armU[1] : b.armU[0]), at.armU, (side ? _KSTF_P1.xyz : _KSTF_P0.xyz))
    KSTF_FOLLOW(armL, (side ? b.armL[1] : b.armL[0]), at.armL, (side ? _KSTF_P3.xyz : _KSTF_P2.xyz))
    KSTF_FOLLOW(legU, (side ? b.legU[1] : b.legU[0]), at.legU, (side ? _KSTF_P5.xyz : _KSTF_P4.xyz))
    KSTF_FOLLOW(legL, (side ? b.legL[1] : b.legL[0]), at.legL, (side ? _KSTF_P7.xyz : _KSTF_P6.xyz))
    float3 r0 = cross(A[1], A[2]), r1 = cross(A[2], A[0]), r2 = cross(A[0], A[1]), q = P - T;
    float det = dot(A[0], r0);
    return (r0 * q.x + r1 * q.y + r2 * q.z) / (abs(det) < 1e-9 ? 1e-9 : det);
}

// reach: how far from the joint its folds begin to fade and end, in limb radii; middle: 1 for the joints whose left and right
// ones meet in the middle of the body, where both must be nothing
float ksJointAmount(float3 rest, float belong, float4 pivot, float3 a, float3 dir, float angle, float2 reach, float middle)
{
    if (belong < 0.004 || angle < 0.05) return 0.0;
    float3 r = rest - pivot.xyz;
    float far = length(r) / pivot.w;
    // not in the crook itself either, where every fold meets in one point
    belong *= (1.0 - smoothstep(reach.x, reach.y, far)) * smoothstep(0.1, 0.6, far);
    belong *= lerp(1.0, smoothstep(0.0, 0.6, abs(rest.x) / pivot.w), middle);
    float s = dot(r, a) / pivot.w;
    float side = dot(r, dir) / pivot.w;
    float zone = exp(-s * s / max(_KSTF_FoldSpread * _KSTF_FoldSpread, 0.01));
    return belong * zone * smoothstep(0.12, 1.15, angle * saturate(side * 0.65 + 0.45));
}

float ksHash(float3 p) { p = frac(p * float3(0.1031, 0.1030, 0.0973)); p += dot(p, p.yxz + 33.33); return frac((p.x + p.y) * p.z); }
float ksNoise(float3 p)
{
    float3 i = floor(p), f = p - i;
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(lerp(ksHash(i), ksHash(i + float3(1, 0, 0)), f.x), lerp(ksHash(i + float3(0, 1, 0)), ksHash(i + float3(1, 1, 0)), f.x), f.y),
                lerp(lerp(ksHash(i + float3(0, 0, 1)), ksHash(i + float3(1, 0, 1)), f.x), lerp(ksHash(i + float3(0, 1, 1)), ksHash(i + 1.0), f.x), f.y), f.z);
}

// The crease pattern of one joint, 0..1. The lines run around the limb, close together where it bends and fanning out
// towards its sides; each one has its own length and strength, so they never read as rings.
float ksCreases(float3 rest, float4 pivot, float3 a, float3 dir, float seed)
{
    float3 r = (rest - pivot.xyz) / pivot.w;
    float s = dot(r, a);
    float3 o = r - a * s;
    float t = 1.0 - clamp(dot(o, dir), -1.0, 1.0);           // 0 on the inner side, 2 on the outer one
    float w = (ksNoise(o * 1.3 + a * s * 0.7 + seed) - 0.5) * 0.55 + (ksNoise(o * 3.3 + a * s * 1.7 + seed * 1.7) - 0.5) * 0.2;
    float u = (s / (0.5 + 0.5 * t) + w) * _KSTF_FoldDensity;
    float id = floor(u), f = u - id - 0.5;
    float sum = 0.0;
    // the line of this cell and its two neighbours, so a wide fold is not cut at the cell border
    [loop] for (int k = -1; k <= 1; k++)
    {
        float n = id + k;
        float h1 = ksHash(float3(n, seed, 7.1)), h2 = ksHash(float3(n, seed, 3.7)), h3 = ksHash(float3(n, seed, 11.3));
        float wander = (ksNoise(o * 1.6 + n * 3.7 + seed) - 0.5) * 1.2 * _KSTF_FoldBreak;           // each on its own way: some meet, some part
        float x = (f - k - (h1 - 0.5) * 0.45 - wander) / max(_KSTF_FoldWidth * (0.6 + 0.8 * h2), 0.05);
        float power = lerp(1.0, smoothstep(0.1, 0.85, h3), _KSTF_FoldBreak);
        float along = lerp(1.0, saturate(ksNoise(o * 2.3 + n * 5.3 + seed) * 1.9 - 0.35), _KSTF_FoldBreak);
        float reach = 0.3 + 1.5 * h2;                                                               // how far round the limb it goes
        // steep on one side, soft on the other: cloth folds over itself
        float prof = x < 0.0 ? exp(-x * x * 5.0) : exp(-x * x * 2.0);
        sum += prof * power * along * (1.0 - smoothstep(reach * 0.5, reach + 0.3, t));
    }
    return sum;
}

struct KsFold { float3 grad; float shade; float amount; };

// belong: x shoulder|elbow, y hip|knee, z spine. Amounts out: per side pairs, spine.
// first: the rest position, or with belong.w (1 left, 2 right) the bones it follows, see ksUnskin. P: where the vertex is now.
void ksFoldVertex(float3 first, float4 belong, float3 P, out float4 amounts, out float spine, out float3 rest)
{
    amounts = 0.0; spine = 0.0; rest = belong.w > 0.5 ? 0.0 : first;
    if (_KSTF_Fold <= 0.0 || belong.x + belong.y + floor(belong.z) <= 0.0) return;
    KsBones b = ksReadBones();
    float shoulder, elbow, hip, knee, sp, unused;
    ksUnpack2(belong.x, shoulder, elbow);
    ksUnpack2(belong.y, hip, knee);
    ksUnpack2(belong.z, sp, unused);
    [branch] if (belong.w > 0.5)
    {
        if (!(b.lower && b.upper)) return;
        rest = ksUnskin(P, first, belong.w > 1.5 ? 1 : 0, b);
    }
    int side = rest.x > 0.0 ? 1 : 0;
    float3 d; float g;
    if (b.upper)
    {
        float4 p0 = side ? _KSTF_P1 : _KSTF_P0; float3 a0 = side ? _KSTF_A1.xyz : _KSTF_A0.xyz;
        float4 p1 = side ? _KSTF_P3 : _KSTF_P2; float3 a1 = side ? _KSTF_A3.xyz : _KSTF_A2.xyz;
        ksBend(b.chest, b.armU[side], a0, d, g); amounts.x = ksJointAmount(rest, shoulder, p0, a0, d, g, float2(1.3, 2.6), 1.0);
        ksBend(b.armU[side], b.armL[side], a1, d, g); amounts.y = ksJointAmount(rest, elbow, p1, a1, d, g, float2(3.0, 5.0), 0.0);
    }
    if (b.lower)
    {
        float4 p0 = side ? _KSTF_P5 : _KSTF_P4; float3 a0 = side ? _KSTF_A5.xyz : _KSTF_A4.xyz;
        float4 p1 = side ? _KSTF_P7 : _KSTF_P6; float3 a1 = side ? _KSTF_A7.xyz : _KSTF_A6.xyz;
        ksBend(b.hips, b.legU[side], a0, d, g); amounts.z = ksJointAmount(rest, hip, p0, a0, d, g, float2(1.5, 2.8), 1.0);
        ksBend(b.legU[side], b.legL[side], a1, d, g); amounts.w = ksJointAmount(rest, knee, p1, a1, d, g, float2(3.0, 5.0), 0.0);
    }
    if (b.lower && b.upper)
    {
        ksBend(b.hips, b.chest, _KSTF_A8.xyz, d, g);
        spine = ksJointAmount(rest, sp, _KSTF_P8, _KSTF_A8.xyz, d, g * 1.6, float2(1.2, 2.2), 0.0);
    }
}

KsFold ksFoldPixel(float3 rest, float4 amounts, float spine)
{
    KsFold f; f.grad = 0.0; f.shade = 0.0; f.amount = 0.0;
    float texel = max(length(ddx(rest)), length(ddy(rest)));
    [branch] if (_KSTF_Fold > 0.0 && dot(amounts, 1.0) + spine > 0.01)
    {
        KsBones b = ksReadBones();
        int side = rest.x > 0.0 ? 1 : 0;
        // one list and one loop: the crease pattern is a long function, and it must be in the shader only once
        float4 p[5]; float3 a[5]; float w[5]; float3x3 up[5], down[5];
        p[0] = side ? _KSTF_P1 : _KSTF_P0; a[0] = side ? _KSTF_A1.xyz : _KSTF_A0.xyz; w[0] = b.upper ? amounts.x : 0.0;
        p[1] = side ? _KSTF_P3 : _KSTF_P2; a[1] = side ? _KSTF_A3.xyz : _KSTF_A2.xyz; w[1] = b.upper ? amounts.y : 0.0;
        p[2] = side ? _KSTF_P5 : _KSTF_P4; a[2] = side ? _KSTF_A5.xyz : _KSTF_A4.xyz; w[2] = b.lower ? amounts.z : 0.0;
        p[3] = side ? _KSTF_P7 : _KSTF_P6; a[3] = side ? _KSTF_A7.xyz : _KSTF_A6.xyz; w[3] = b.lower ? amounts.w : 0.0;
        p[4] = _KSTF_P8;                   a[4] = _KSTF_A8.xyz;                       w[4] = b.lower && b.upper ? spine : 0.0;
        float3x3 au = side ? b.armU[1] : b.armU[0], al = side ? b.armL[1] : b.armL[0];
        float3x3 lu = side ? b.legU[1] : b.legU[0], ll = side ? b.legL[1] : b.legL[0];
        up[0] = b.chest; down[0] = au;
        up[1] = au;      down[1] = al;
        up[2] = b.hips;  down[2] = lu;
        up[3] = lu;      down[3] = ll;
        up[4] = b.hips;  down[4] = b.chest;
        [loop] for (int j = 0; j < 5; j++)
        {
            float amount = w[j];
            [branch] if (amount > 0.01)
            {
                float4 pivot = p[j];
                float3 axis = a[j], d; float angle;
                ksBend(up[j], down[j], axis, d, angle);
                // a fold thinner than a pixel would sparkle: let it go instead
                float cell = pivot.w * 0.5 / max(_KSTF_FoldDensity, 0.1);
                amount *= 1.0 - smoothstep(0.35, 1.0, texel / cell);
                float e = cell * 0.12, seed = 1.3 + j * 1.6 + (j < 4 ? side * 17.0 : 0.0);
                float h0 = 0.0;
                float3 h = 0.0;
                [loop] for (int q = 0; q < 4; q++)
                {
                    float3 o = float3(q == 1 ? 1.0 : 0.0, q == 2 ? 1.0 : 0.0, q == 3 ? 1.0 : 0.0);
                    float c = ksCreases(rest + o * e, pivot, axis, d, seed);
                    h0 += q == 0 ? c : 0.0;
                    h += o * c;
                }
                f.grad += (h - h0) / e * (amount * cell * 0.55);            // in units of the fold's own size: any body scale looks the same
                f.shade += (saturate(h0) - 0.45) * amount;
                f.amount = max(f.amount, amount);
            }
        }
        f.grad *= _KSTF_Fold;
    }
    return f;
}

// The slope of the folds (rest space) as a change of the world normal: through the screen derivatives of both positions,
// so it needs no tangents, no UVs and no normal map, and it follows the stretch of the pose.
float3 ksFoldNormal(float3 N, float3 worldPos, float3 rest, float3 grad)
{
    float3 px = ddx(worldPos), py = ddy(worldPos);
    float hx = dot(grad, ddx(rest)), hy = dot(grad, ddy(rest));
    float3 r1 = cross(py, N), r2 = cross(N, px);
    float det = dot(px, r1);
    float3 g = (hx * r1 + hy * r2) * (det < 0.0 ? -1.0 : 1.0) / max(abs(det), 1e-14);
    float l = length(g);
    g *= min(1.0, 2.2 / max(l, 1e-6));                       // a grazing triangle must not flip the normal
    return -g;
}

// ------------------------------------------------------------------------------------------------ what the wrappers call

// a: world position before the touch, touch mask. b: rest position, spine. c: fold amounts. n: world normal before the touch,
// 1 to 8 long for a thin part to a thick one; how much it ignores its own hand, below 0 for the left one and above for the
// right one, or 3 for lashes and eyes, which follow the skin without its light.
struct KsVary { float4 a; float4 b; float4 c; float4 n; };

float2 ksOwn(float k) { return k > 1.01 ? float2(1.0, 1.0) : 1.0 - saturate(float2(-k, k)); }

// The vertex goes in; its normal is only turned when no pixel of ours will do it better (bendHere).
KsVary ksVertex(inout float3 osPos, inout float3 osNormal, float4 d0, float4 d1, bool bendHere)
{
    KsVary o;
    float mask, selfMask, spine, thick;
    ksUnpack2(d0.w, mask, selfMask);
    ksUnpack2(d1.z, spine, thick);
    mask *= saturate(_KSTF_Touch);
    float3 P = mul(unity_ObjectToWorld, float4(osPos, 1.0)).xyz;
    float3 N = ksSafeNorm(mul(osNormal, (float3x3)unity_WorldToObject));
    o.a = float4(P, mask);
    bool right = d1.w >= 1.0 ? d1.w >= 2.0 : d0.x > 0.0;
    float ignore = right ? 1.0 - selfMask : selfMask - 1.0;
    o.n = float4(N * (1.0 + 7.0 * thick), frac(d1.w) > 0.1 ? 3.0 : ignore);
    KsTouch t = ksTouchAt(P, N, mask, ksOwn(ignore), thick);
    if (t.depth != 0.0)
    {
        // precise: a second layer on the same faces must land on the very same spot, and _KSTF_Lift keeps it just above, as
        // much where the skin hardly gives way
        precise float3 ksTo = P - N * (t.depth - abs(t.depth) * (_KSTF_Lift / max(mask, 0.1))) + t.pull;
        precise float3 ksOs = mul(unity_WorldToObject, float4(ksTo, 1.0)).xyz;
        osPos = ksOs;
        if (bendHere) osNormal = ksSafeNorm(mul(ksSafeNorm(N + t.grad), (float3x3)unity_ObjectToWorld));
    }
    ksFoldVertex(d0.xyz, d1, P, o.c, o.b.w, o.b.xyz);
    return o;
}

static float3 ksDelta = 0.0;      // change of the world normal at this pixel
static KsFold ksF;
static float ksGlow = 0.0, ksDent = 0.0;

void ksPixel(KsVary v)
{
    ksF = ksFoldPixel(v.b.xyz, v.c, v.b.w);
    float3 N = ksSafeNorm(v.n.xyz);
    ksDelta = ksF.amount > 0.0 ? ksFoldNormal(N, v.a.xyz, v.b.xyz, ksF.grad) : 0.0;
    // per pixel, so the dent and its light are round on a mesh that has few polygons there
    KsTouch t = ksTouchAt(v.a.xyz, N, v.a.w, ksOwn(v.n.w), saturate((length(v.n.xyz) - 1.0) / 7.0));
    ksDelta += t.grad;
    ksGlow = t.glow * (1.0 - saturate(v.n.w * 0.5 - 0.5));
    ksDent = saturate(t.depth / max(_KSTF_Depth, 1e-4));
}

// Adds the folds to a value the shader interpolates, if that value really is the world normal here (some shaders keep an
// object or view space normal under the same name: those are left alone). Its length is kept.
bool ksBendNormal(inout float3 n, float3 trueN)
{
    float len = length(n);
    if (len < 0.2 || len > 5.0 || dot(n, ksSafeNorm(trueN)) < 0.93 * len) return false;
    n = ksSafeNorm(n / len + ksDelta) * len;
    return true;
}

// bent: 1 when the shader's own lighting already uses the bent normal (a flat toon one may still ignore it); 0 when only the
// colour can show it
void ksColour(inout float3 rgb, KsVary v, float bent, float light)
{
    if (ksF.amount > 0.0 || ksGlow > 0.0)
    {
        float k = (1.0 + ksF.shade * _KSTF_FoldShade * _KSTF_Fold) * (1.0 - 0.25 * ksDent);
        float3 L = dot(_WorldSpaceLightPos0.xyz, _WorldSpaceLightPos0.xyz) > 0.01 && _WorldSpaceLightPos0.w < 0.5
                 ? _WorldSpaceLightPos0.xyz : float3(0.35, 0.85, 0.4);
        float3 N = ksSafeNorm(v.n.xyz);
        k += (bent > 0.5 ? 0.4 : 1.0) * clamp(dot(ksSafeNorm(N + ksDelta) - N, ksSafeNorm(L)), -0.6, 0.6);
        rgb *= max(k, 0.05);
    }
    float g = saturate(ksGlow);
    rgb = lerp(rgb, rgb * _KSTF_Tint.rgb, g * _KSTF_Tint.a);
    rgb += _KSTF_Glow.rgb * (g * light);
}

// What travels from the vertex to the pixel, before everything the shader itself sends.
struct KsTfExtra { float4 a : KSTFA; float4 b : KSTFB; float4 c : KSTFC; float4 n : KSTFN; };
KsTfExtra ksPack(KsVary v) { KsTfExtra x; x.a = v.a; x.b = v.b; x.c = v.c; x.n = v.n; return x; }
KsVary ksUnpack(KsTfExtra x) { KsVary v; v.a = x.a; v.b = x.b; v.c = x.c; v.n = x.n; return v; }

// For passes with a geometry or tessellation stage, which carry nothing of ours: the light alone, from where the pixel is.
#define KSTF_GLOW_ZONE(name) { \
    int ksn = min(asint(_VRChatContact_Data_##name[KSTF_SELF].y), 8); \
    [loop] for (int ksi = 0; ksi < ksn; ksi++) { \
        float ksr = (asuint(_VRChatContact_Data_##name[ksi].y) & 1u) != 0u ? _KSTF_Palm : _KSTF_Finger; \
        float ksl = (asuint(_VRChatContact_Data_##name[ksi].y) & 1u) != 0u ? _KSTF_Palm : 0.0; \
        float4x4 ksm = _VRChatContact_Transforms_##name[ksi]; \
        float3 ksax = ksSafeNorm(ksm._m01_m11_m21), ksc = ksm._m03_m13_m23; \
        float ksq = max(length(ksc + ksax * clamp(dot(w - ksc, ksax), -ksl, ksl) - w) - ksr, 0.0) / max(_KSTF_Radius * max(_KSTF_GlowSize, 0.05), 1e-4); \
        g = max(g, exp(-ksq * ksq * 2.0)); } }

void ksGlowPixel(inout float3 rgb, float3 w, float light)
{
    [branch] if (_KSTF_Touch > 0.0)
    {
        float g = 0.0;
        KSTF_GLOW_ZONE(KSTouchTorso) KSTF_GLOW_ZONE(KSTouchHead) KSTF_GLOW_ZONE(KSTouchArmL)
        KSTF_GLOW_ZONE(KSTouchArmR) KSTF_GLOW_ZONE(KSTouchLegL) KSTF_GLOW_ZONE(KSTouchLegR)
        g *= saturate(_KSTF_Touch);
        rgb = lerp(rgb, rgb * _KSTF_Tint.rgb, g * _KSTF_Tint.a);
        rgb += _KSTF_Glow.rgb * (g * light);
    }
}

#endif
