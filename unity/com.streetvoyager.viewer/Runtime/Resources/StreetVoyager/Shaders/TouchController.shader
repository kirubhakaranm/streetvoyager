// The user's Quest Touch Plus controllers (ControllerHint.cs): Meta's texture, lit from the viewer's side
// so it reads in dark surroundings as well as in the street, and the button a step asks for glowing teal. Each vertex
// carries its button in the red channel of its colour (0 the body, else part + 1, times 30; set from the skin's
// bone weights), so exactly that button's geometry lights up.
Shader "StreetVoyager/TouchController"
{
    Properties
    {
        _MainTex ("Base colour (AO in rgb)", 2D) = "white" {}
        _Highlight ("Highlighted part (0 = none)", Float) = 0
        _Glow ("Highlight colour", Color) = (0.435, 0.89, 0.839, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float _Highlight;
            fixed4 _Glow;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 view : TEXCOORD2;
                float part : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.view = normalize(_WorldSpaceCameraPos - mul(unity_ObjectToWorld, v.vertex).xyz);
                o.part = round(v.color.r * 255.0 / 30.0);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float3 n = normalize(i.normal);
                fixed3 albedo = tex2D(_MainTex, i.uv).rgb;
                float facing = saturate(dot(n, i.view));
                float top = saturate(n.y * 0.5 + 0.5);
                fixed3 col = albedo * (0.35 + 0.55 * facing + 0.25 * top);
                // the asked-for button: teal, pulsing, brightest at its edges
                float lit = (_Highlight > 0.5 && abs(i.part - _Highlight) < 0.5) ? 1.0 : 0.0;
                float pulse = 0.55 + 0.45 * sin(_Time.y * 6.0);
                float rim = pow(1.0 - facing, 2.0);
                col = lerp(col, _Glow.rgb * (0.7 + 0.6 * pulse) + _Glow.rgb * rim * 1.5, lit);
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}
