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
// From below (_Underwater set by C#, e.g. the Diving mod while the camera is under the sea): a second pass draws the
// surface's underside: the sky and the sun through Snell's window, rippled by the waves, and outside it the surface
// mirrors the water below (total internal reflection). The scene's fog, murky while under water, does the rest.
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
        _FresnelBase ("Reflection looking straight down", Range(0, 1)) = 0.02
        _FresnelPower ("Fresnel falloff", Range(0.5, 8)) = 5
        _ReflectWaves ("Wave tilt in the reflection", Range(0, 1)) = 1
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
        _Footprint ("Sea footprint (where the game had sea)", 2D) = "white" {}
        _CharacterDepth ("Characters' eye depth (0: none)", 2D) = "black" {}
        _FootprintRect ("Footprint: corner x, z; 1 / width, 1 / depth (0: none)", Vector) = (0, 0, 0, 0)
        _Underwater ("Camera under water (draws the underside)", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent-10" "RenderType"="Transparent" "IgnoreProjector"="True" "ForceNoShadowCasting"="True" }

        GrabPass { "_WaterGrab" }

        CGINCLUDE
            #include "UnityCG.cginc"
            #include "UnityLightingCommon.cginc"

            #define WAVES 12
            float4 _WaveA[WAVES];   // direction x, direction z, k = 2pi / wavelength, omega (angular speed)
            float4 _WaveB[WAVES];   // amplitude (m), Q (steepness), phase, wavelength (m)

            float4 _DeepColor, _ScatterColor, _Absorption, _FoamColor, _WindDir;
            float _Clarity, _Refraction, _ReflectionStrength, _PlanarAmount, _ReflectionDistort;
            float _FresnelBase, _FresnelPower, _ReflectWaves;
            float _SunGloss, _SunIntensity, _SSS, _DisplaceScale, _FollowCamera, _GridSnap;
            float _DetailScale, _DetailStrength, _RippleSpeed, _FoamScale, _ShoreFoam, _CrestFoam, _CrestFoamStart;
            sampler2D _NormalTex, _FoamTex, _ReflectionTex, _WaterGrab, _Footprint, _CharacterDepth;
            float4 _FootprintRect;
            float _Underwater;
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

        ENDCG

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
            fixed4 frag (v2f i) : SV_Target
            {
                // no sea in the holes of the game's own sea mesh (ground below sea level inside an island)
                if (_FootprintRect.z > 0)
                    clip(tex2D(_Footprint, (i.grid - _FootprintRect.xy) * _FootprintRect.zw).r - 0.5);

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
                // Reflection and Fresnel see the waves tilted by _ReflectWaves (1: fully). At grazing angles each wave
                // face is either turned away (reflects almost everything: shiny) or towards you (almost see-through):
                // flattening the normal here, or a softer falloff, evens out those patches.
                float3 Nr = normalize(lerp(float3(0, 1, 0), N, _ReflectWaves));
                float fresnel = _FresnelBase + (1 - _FresnelBase) * pow(1 - saturate(dot(Nr, V)), _FresnelPower);

                // --- reflection
                float3 R = reflect(-V, Nr);
                R.y = abs(R.y);
                float3 sky = texCUBElod(_SkyCube, float4(R, saturate(footprint) * 4)).rgb;
                float2 suv = i.screen.xy / i.screen.w;
                // the waves bend the reflection by a distance in the world (not a fraction of the screen, which far
                // away is metres: it pulled the sky above the waterline in the reflection onto the shore of distant cliffs)
                // (the full wave normal, whatever _ReflectWaves is: through Nr the bend all but vanished)
                float2 bend = N.xz * _ReflectionDistort * 0.5 * float2(unity_CameraProjection._m00, unity_CameraProjection._m11) / max(i.screen.w, 0.5);
                // The reflection is rendered at a fraction of the screen's resolution. Where something stands in the
                // water, its mirror image starts at the waterline and above that the reflection holds sky (what's under
                // the water isn't rendered), so a coarse texel there blends rock with sky: a pale line at the shore.
                // Look 1.5 texels further into the mirror image, i.e. towards where world "down" points on screen.
                float4 downClip = mul(UNITY_MATRIX_VP, float4(i.world - float3(0, 1, 0), 1));
                float2 down = downClip.xy / downClip.w * float2(0.5, 0.5 * _ProjectionParams.x) + 0.5 - suv;
                down = down / max(length(down), 1e-5);
                float2 intoMirror = down * _ReflectionTex_TexelSize.xy * 1.5;
                // The reflection mirrors the scene in the sea's rest plane, and holds nothing from under the water
                // (else a dragon's body under the water shows in it, above the water). Where a crest lifts the surface
                // by h, a mirror there shows what the rest plane's image has 2h lower: look there, or a crest against
                // a cliff shows the sky past the cliff's waterline. (A trough's mirror image is already in there.)
                float4 liftClip = mul(UNITY_MATRIX_VP, float4(i.world - float3(0, 2 * max(i.height, 0), 0), 1));
                float2 ruv = liftClip.xy / liftClip.w * float2(0.5, 0.5 * _ProjectionParams.x) + 0.5;
                // (capped: right in front of a low camera that step is hundreds of pixels, to the edge of the
                // reflection, which smeared bright streaks over the near water; 20 m out it's a few dozen at most)
                float2 lift = ruv - suv;
                ruv = suv + lift * min(1, 0.03 / max(length(lift), 1e-5));
                float3 planar = tex2D(_ReflectionTex, ruv + bend + intoMirror).rgb;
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

                // --- foam: shallow water at the shore and folding crests, broken up by the foam pattern.
                // Not over flat ground: a rock shelf or a beach flattened to the water's height, lying just under the
                // surface, foamed all over, a white sheet that flickered as the waves crossed it. The ground's slope
                // comes from the depth texture; beaches and rocks are far steeper than 5 cm per metre.
                float below = sceneEye - waterEye;
                float3 ray = (i.world - _WorldSpaceCameraPos) / waterEye;   // scaled to eye depth 1: affine on screen
                float3 ground = _WorldSpaceCameraPos + ray * sceneEye;
                float2 ux = ddx(suv), uy = ddy(suv);
                float3 rx = ddx(ray), ry = ddy(ray);
                float eR = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, suv + ux));
                float eL = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, suv - ux));
                float eU = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, suv + uy));
                float eD = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, suv - uy));
                // the ground's tangents, each from the neighbour on the same surface (not across an edge to
                // something further back)
                float3 tx = abs(eR - sceneEye) < abs(sceneEye - eL) ? (ray + rx) * eR - ray * sceneEye : ray * sceneEye - (ray - rx) * eL;
                float3 ty = abs(eU - sceneEye) < abs(sceneEye - eD) ? (ray + ry) * eU - ray * sceneEye : ray * sceneEye - (ray - ry) * eD;
                float3 gn = cross(tx, ty);
                float upness = abs(gn.y) / max(length(gn), 1e-6);
                float slope = sqrt(saturate(1 - upness * upness)) / max(upness, 1e-3);   // metres up per metre across
                float steep = smoothstep(0.02, 0.06, slope);
                // The foot of a cliff standing on flat ground at the water's own height read as a shoreline too (the
                // surface runs through that sand to it): a dashed foam line above the sand. A few pixels toward the
                // camera from a real waterline the ground is deeper; from that one it's still level ground.
                float restY = i.world.y - i.height;
                float toCam = ddy(waterEye) > 0 ? -4 : 4;
                float eF = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, suv + uy * toCam));
                float3 gF = _WorldSpaceCameraPos + (ray + ry * toCam) * eF;
                steep *= smoothstep(0.005, 0.015, abs(gF.y - restY));
                // only where the scene is behind the water: at the edges of things in front of it (dock planks,
                // posts) the depth texture can disagree with what's drawn by a pixel, which read as zero depth: a rim.
                // And not on characters: a dragon's back or fin just under the surface isn't shore (it foamed white).
                float charEye = tex2D(_CharacterDepth, suv).r;
                bool character = charEye > 0 && abs(charEye - sceneEye) < 0.3 + 0.02 * sceneEye;
                float shallow = below > -0.02 && !character
                    ? saturate(1 - max(below, 0) / max(_ShoreFoam, 0.01)) * saturate(_ShoreFoam * 50) * steep : 0;
                float crestFoam = saturate((_CrestFoamStart - J) * 3) * _CrestFoam;
                float2 fuv = i.grid / _FoamScale;
                float pattern = (tex2D(_FoamTex, fuv + wind * t * 0.04).r + tex2D(_FoamTex, fuv * 2.7 - wind * t * 0.07).g) * 0.5;
                float foam = saturate(max(shallow * shallow, crestFoam) * 2.2 - (1 - pattern) * 1.6);
                float3 foamLit = _FoamColor.rgb * (ambient + sun * saturate(dot(N, L) * 0.7 + 0.3));
                col = lerp(col, foamLit, foam);

                UNITY_APPLY_FOG(i.fogCoord, col);
                // Flat ground at the water's own height (New Berk's lake beach is flattened to exactly the lake's
                // level) fights the water for every pixel, crawling as you move. Within 2 cm of flat ground (straight
                // down) the water shows what's behind it, so both look like sand. (Not at a rock face or post: there
                // those last centimetres are the foam line.)
                float level = below > -0.02 ? max(saturate((i.world.y - ground.y - 0.005) / 0.015), steep) : 1;
                col = lerp(tex2D(_WaterGrab, guv).rgb, col, level);
                return fixed4(col, 1);
            }
            ENDCG
        }

        // The underside, seen from under water
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            ZWrite On
            Cull Front

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment under
            #pragma target 4.0
            #pragma multi_compile_fog

            fixed4 under (v2f i) : SV_Target
            {
                if (_Underwater < 0.5) discard;
                if (_FootprintRect.z > 0)
                    clip(tex2D(_Footprint, (i.grid - _FootprintRect.xy) * _FootprintRect.zw).r - 0.5);
                float t = _Time.y;
                float2 wind = normalize(_WindDir.xy + float2(0, 1e-4));
                float footprint = max(length(fwidth(i.grid)), 0.005);
                float J;
                float3 N = WaveNormal(i.grid, footprint, J);
                float2 r1 = tex2D(_NormalTex, (i.grid + wind * t * _RippleSpeed) / _DetailScale).rg * 2 - 1;
                float2 r2 = tex2D(_NormalTex, (i.grid.yx * float2(1, -1) + wind * t * _RippleSpeed * 0.6) / (_DetailScale * 2.3)).rg * 2 - 1;
                float rippleFade = _DetailStrength * saturate(1.5 - footprint / _DetailScale * 4);
                N = normalize(N + float3(r1.x + r2.x * 0.8, 0, r1.y + r2.y * 0.8) * rippleFade);

                float3 I = normalize(i.world - _WorldSpaceCameraPos);   // looking up at the surface
                float3 T = refract(I, -N, 1.333);                       // out into the air (water to air); zero past the critical angle
                float3 L = normalize(_WorldSpaceLightPos0.xyz);
                float3 murk = unity_FogColor.rgb;
                // outside the window the surface mirrors the water below: the murk, a little darker
                float3 col = murk * 0.8;
                if (dot(T, T) > 0.01)
                {
                    float cosI = saturate(dot(-I, -N));
                    float cosT = saturate(dot(T, N));
                    // Fresnel (Schlick on the larger angle): the window's edge turns to mirror
                    float reflectance = 0.02 + 0.98 * pow(1 - min(cosI, cosT), 5);
                    float3 sky = texCUBElod(_SkyCube, float4(T, 2)).rgb;
                    // the sun through the rippled surface: a sharp core and a wide glow
                    float sunDot = saturate(dot(T, L));
                    float3 sunLight = _LightColor0.rgb * (pow(sunDot, 600) * _SunIntensity * 4 + pow(sunDot, 12) * 0.6) * saturate(L.y * 4);
                    // light comes down through the water: tint the window by what it travelled through
                    float3 window = (sky + sunLight) * lerp(float3(1, 1, 1), _ScatterColor.rgb * 2, 0.35);
                    col = lerp(window, col, reflectance);
                }
                UNITY_APPLY_FOG(i.fogCoord, col);
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}
