// The eye depth of the characters (every skinned mesh: avatars, dragons), drawn by the WaterShader mod into a
// half-resolution mask before each camera renders. The water compares it with the depth texture: where the nearest
// thing under the surface is a character (a dragon's back just under the water), it's not shore, so no shore foam.
Shader "WaterShader/CharacterDepth"
{
    SubShader
    {
        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct v2f
            {
                float4 pos : SV_POSITION;
                float eye : TEXCOORD0;
            };

            v2f vert (float4 vertex : POSITION)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(vertex);
                o.eye = -UnityObjectToViewPos(vertex).z;
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                return i.eye;
            }
            ENDCG
        }
    }
}
