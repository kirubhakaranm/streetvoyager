// Car interior (SimpleCabin.cs): solid colour with soft light from above plus an optional glow. Drawn after the
// splats (transparent queue, but opaque and writing depth), so the interior covers the street behind it.
Shader "StreetVoyager/Cockpit"
{
    Properties
    {
        _Color ("Color", Color) = (0.2, 0.2, 0.2, 1)
        _Emission ("Emission", Color) = (0, 0, 0, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+100" "RenderType" = "Opaque" }
        ZWrite On
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color, _Emission;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata_base v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag (v2f i, fixed facing : VFACE) : SV_Target
            {
                float3 n = normalize(i.normal) * (facing > 0 ? 1 : -1);
                float light = 0.45 + 0.55 * saturate(dot(n, normalize(float3(0.2, 0.9, -0.35))));
                return fixed4(_Color.rgb * light + _Emission.rgb, 1);
            }
            ENDCG
        }
    }
}
