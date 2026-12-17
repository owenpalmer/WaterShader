// Realistic water for School of Dragons (built-in pipeline, forward, D3D11). Compiled into bundle/watershader by
// build-bundle.sh; the WaterShader mod puts it on the game's water.
//
// Surface: up to 12 Gerstner waves (C# fills _WaveA/_WaveB from wind, height and choppiness). The vertex shader
// displaces the camera-following ocean grid (each wave fades out where the grid is too coarse for it); the fragment
// shader evaluates every wave again for an exact per-pixel normal and the surface's compression (Jacobian, for crest
// foam), plus two scrolling ripple normal maps.
// Colour: Fresnel blend of reflection (planar camera, or the sky cubemap) and refraction (the grabbed scene behind,
// absorbed per colour channel over the distance the light travels through water, from the depth texture), plus sun
// glint, light through wave crests, and foam at the shore and on folding crests.
Shader "WaterShader/Water"
{
    Properties
    {
        _DeepColor ("Deep water", Color) = (0.015, 0.09, 0.15, 1)
        _ScatterColor ("Light through crests", Color) = (0.10, 0.50, 0.42, 1)
        _Absorption ("Absorption per metre (RGB)", Vector) = (0.45, 0.12, 0.08, 0)
        _Clarity ("Clarity", Range(0.05, 4)) = 1
        _Refraction ("Refraction", Range(0, 0.2)) = 0.04
        _ReflectionStrength ("Reflection", Range(0, 1.5)) = 1
        _PlanarAmount ("Planar reflection", Range(0, 1)) = 0
        _ReflectionDistort ("Reflection distortion (m)", Range(0, 2)) = 0.4
        _SunGloss ("Sun gloss", Range(16, 4096)) = 1200
        _SunIntensity ("Sun glint", Range(0, 20)) = 5
        _SSS ("Crest glow", Range(0, 3)) = 0.8
        _DisplaceScale ("Displacement", Range(0, 2)) = 1
        _FollowCamera ("Follow camera (ocean grid)", Float) = 0
        _GridSnap ("Grid snap (m)", Float) = 1
        _NormalTex ("Ripple normals", 2D) = "bump" {}
        _DetailScale ("Ripple tile (m)", Float) = 6
        _DetailStrength ("Ripples", Range(0, 2)) = 0.5
        _RippleSpeed ("Ripple speed (m/s)", Float) = 0.5
        _FoamTex ("Foam pattern", 2D) = "white" {}
        _FoamScale ("Foam tile (m)", Float) = 8
        _ShoreFoam ("Shore foam depth (m)", Range(0, 4)) = 0.8
        _CrestFoam ("Crest foam", Range(0, 2)) = 0.6
        _CrestFoamStart ("Crest foam below Jacobian", Range(0, 1.2)) = 0.6
        _FoamColor ("Foam", Color) = (0.9, 0.93, 0.94, 1)
        _WindDir ("Wind direction (xz)", Vector) = (0, 1, 0, 0)
        _SkyCube ("Sky", Cube) = "" {}
        _ReflectionTex ("Planar reflection", 2D) = "black" {}
    }

    SubShader
    {
        Tags { "Queue"="Transparent-10" "RenderType"="Transparent" "IgnoreProjector"="True" "ForceNoShadowCasting"="True" }

        GrabPass { "_WaterGrab" }

        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            ZWrite On
            Cull Back

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.0
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            #include "UnityLightingCommon.cginc"

            #define WAVES 12
            float4 _WaveA[WAVES];   // direction x, direction z, k = 2pi / wavelength, omega (angular speed)
            float4 _WaveB[WAVES];   // amplitude (m), Q (steepness), phase, wavelength (m)

            float4 _DeepColor, _ScatterColor, _Absorption, _FoamColor, _WindDir;
            float _Clarity, _Refraction, _ReflectionStrength, _PlanarAmount, _ReflectionDistort;
            float _SunGloss, _SunIntensity, _SSS, _DisplaceScale, _FollowCamera, _GridSnap;
            float _DetailScale, _DetailStrength, _RippleSpeed, _FoamScale, _ShoreFoam, _CrestFoam, _CrestFoamStart;
            sampler2D _NormalTex, _FoamTex, _ReflectionTex, _WaterGrab;
            float4 _ReflectionTex_TexelSize;
            samplerCUBE _SkyCube;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            struct appdata
            {
                float4 vertex : POSITION;
                float2 cell : TEXCOORD0;    // ocean grid: the grid's cell size here (m)
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;   // displaced surface point
                float2 grid : TEXCOORD1;    // undisplaced x, z: where the waves are evaluated
                float4 screen : TEXCOORD2;
                float4 grab : TEXCOORD3;
                float height : TEXCOORD4;   // displacement above the rest level (m)
                UNITY_FOG_COORDS(5)
            };

            v2f vert (appdata v)
            {
                v2f o;
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                if (_FollowCamera > 0.5)
                    wp.xz += floor(_WorldSpaceCameraPos.xz / _GridSnap) * _GridSnap;
                float2 grid = wp.xz;
                float cell = max(v.cell.x, 0.01);
                float t = _Time.y;
                float3 d = 0;
                [unroll] for (int i = 0; i < WAVES; i++)
                {
                    float4 a = _WaveA[i], b = _WaveB[i];
                    // a wave needs about 8 grid cells per wavelength to show as geometry; fade it in from 4
                    float A = b.x * _DisplaceScale * saturate((b.w / cell - 4) * 0.25);
                    float s, c;
                    sincos(a.z * dot(a.xy, grid) - a.w * t + b.z, s, c);
                    d.xz += b.y * A * a.xy * c;
                    d.y += A * s;
                }
                wp += d;
                o.world = wp;
                o.grid = grid;
                o.height = d.y;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                o.screen = ComputeScreenPos(o.pos);
                o.grab = ComputeGrabScreenPos(o.pos);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            // Exact normal of the Gerstner surface at grid point p, and its Jacobian (below 1 where the surface
            // bunches up: crests; below 0 it folds over). Waves smaller than a few pixels fade out (no sparkle).
            float3 WaveNormal (float2 p, float footprint, out float jacobian)
            {
                float t = _Time.y;
                float3 tx = float3(1, 0, 0), tz = float3(0, 0, 1);
                [unroll] for (int i = 0; i < WAVES; i++)
                {
                    float4 a = _WaveA[i], b = _WaveB[i];
                    float kA = a.z * b.x * saturate(b.w / (footprint * 6) - 0.5);
                    float s, c;
                    sincos(a.z * dot(a.xy, p) - a.w * t + b.z, s, c);
                    float q = b.y * kA * s;
                    tx += float3(-q * a.x * a.x, kA * a.x * c, -q * a.x * a.y);
                    tz += float3(-q * a.x * a.y, kA * a.y * c, -q * a.y * a.y);
                }
                jacobian = tx.x * tz.z - tx.z * tz.x;
                return normalize(cross(tz, tx));
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float t = _Time.y;
                float2 wind = normalize(_WindDir.xy + float2(0, 1e-4));
                float footprint = max(length(fwidth(i.grid)), 0.005);

                // --- normal: waves + two ripple layers drifting with the wind
                float J;
                float3 N = WaveNormal(i.grid, footprint, J);
                float2 r1 = tex2D(_NormalTex, (i.grid + wind * t * _RippleSpeed) / _DetailScale).rg * 2 - 1;
                float2 r2 = tex2D(_NormalTex, (i.grid.yx * float2(1, -1) + wind * t * _RippleSpeed * 0.6) / (_DetailScale * 2.3)).rg * 2 - 1;
                float rippleFade = _DetailStrength * saturate(1.5 - footprint / _DetailScale * 4);
                N = normalize(N + float3(r1.x + r2.x * 0.8, 0, r1.y + r2.y * 0.8) * rippleFade);

                float3 V = normalize(_WorldSpaceCameraPos - i.world);
                float3 L = normalize(_WorldSpaceLightPos0.xyz);
                float3 sun = _LightColor0.rgb;
                float3 ambient = ShadeSH9(float4(0, 1, 0, 1));
                float NdotV = saturate(dot(N, V));
                float fresnel = 0.02 + 0.98 * pow(1 - NdotV, 5);

                // --- reflection
                float3 R = reflect(-V, N);
                R.y = abs(R.y);
                float3 sky = texCUBElod(_SkyCube, float4(R, saturate(footprint) * 4)).rgb;
                float2 suv = i.screen.xy / i.screen.w;
                // the waves bend the reflection by a distance in the world (not a fraction of the screen, which far
                // away is metres: it pulled the sky above the waterline in the reflection onto the shore of distant cliffs)
                float2 bend = N.xz * _ReflectionDistort * 0.5 * float2(unity_CameraProjection._m00, unity_CameraProjection._m11) / max(i.screen.w, 0.5);
                // The reflection is rendered at a fraction of the screen's resolution. Where something stands in the
                // water, its mirror image starts at the waterline and above that the reflection holds sky (what's under
                // the water isn't rendered), so a coarse texel there blends rock with sky: a pale line at the shore.
                // Look 1.5 texels further into the mirror image, i.e. towards where world "down" points on screen.
                float4 downClip = mul(UNITY_MATRIX_VP, float4(i.world - float3(0, 1, 0), 1));
                float2 down = downClip.xy / downClip.w * float2(0.5, 0.5 * _ProjectionParams.x) + 0.5 - suv;
                down = down / max(length(down), 1e-5);
                float2 intoMirror = down * _ReflectionTex_TexelSize.xy * 1.5;
                float3 planar = tex2D(_ReflectionTex, suv + bend + intoMirror).rgb;
                float3 reflection = lerp(sky, planar, _PlanarAmount) * _ReflectionStrength;

                // --- refraction: the scene behind, bent by the normal, absorbed along the path through the water
                float2 guv = i.grab.xy / i.grab.w;
                float flip = abs(guv.y - suv.y) > 0.001 ? -1 : 1;
                float waterEye = i.screen.w;
                float sceneEye = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, suv));
                float2 offset = N.xz * _Refraction * saturate((sceneEye - waterEye) * 0.5);
                float bentEye = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, suv + offset));
                if (bentEye < waterEye) { offset = 0; bentEye = sceneEye; }   // don't show things in front of the water
                float3 behind = tex2D(_WaterGrab, guv + offset * float2(1, flip)).rgb;
                float path = max(bentEye - waterEye, 0) * length(_WorldSpaceCameraPos - i.world) / waterEye;
                float3 transmit = exp(-_Absorption.rgb * path / _Clarity);
                float3 lit = ambient + sun * saturate(L.y);
                float3 refraction = behind * transmit + _DeepColor.rgb * lit * (1 - transmit);

                // --- light through the crests (looking towards the sun), sun glint
                float crest = saturate(i.height * 0.6 + 0.4);
                float through = pow(saturate(dot(V, -L) * 0.6 + 0.4 + N.y * 0.0), 4) * crest * (1 - NdotV * 0.5);
                refraction += _ScatterColor.rgb * sun * through * _SSS;
                float3 H = normalize(L + V);
                // far away a pixel covers many wave facets: the highlight widens (no sparkle), and dims as it widens,
                // keeping its energy (normalised Blinn-Phong); at full brightness it lit far water in every direction,
                // a pale band along the horizon and under distant cliffs
                float gloss = _SunGloss / (1 + footprint * 8);
                float glint = pow(saturate(dot(N, H)), gloss) * (gloss + 8) / (_SunGloss + 8) * _SunIntensity * saturate(L.y * 4);

                float3 col = lerp(refraction, reflection, fresnel) + sun * glint;

                // --- foam: shallow water at the shore and folding crests, broken up by the foam pattern
                // only where the scene is behind the water: at the edges of things in front of it (dock planks,
                // posts) the depth texture can disagree with what's drawn by a pixel, which read as zero depth: a rim
                float below = sceneEye - waterEye;
                float shallow = below > -0.02 ? saturate(1 - max(below, 0) / max(_ShoreFoam, 0.01)) * saturate(_ShoreFoam * 50) : 0;
                float crestFoam = saturate((_CrestFoamStart - J) * 3) * _CrestFoam;
                float2 fuv = i.grid / _FoamScale;
                float pattern = (tex2D(_FoamTex, fuv + wind * t * 0.04).r + tex2D(_FoamTex, fuv * 2.7 - wind * t * 0.07).g) * 0.5;
                float foam = saturate(max(shallow * shallow, crestFoam) * 2.2 - (1 - pattern) * 1.6);
                float3 foamLit = _FoamColor.rgb * (ambient + sun * saturate(dot(N, L) * 0.7 + 0.3));
                col = lerp(col, foamLit, foam);

                UNITY_APPLY_FOG(i.fogCoord, col);
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}
