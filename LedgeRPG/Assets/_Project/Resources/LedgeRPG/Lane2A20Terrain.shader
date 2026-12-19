// Lane 2 (opt-in, --lane2-a20): the a20 terrain study's surface, drawn with its baked material colour (linear RGB in the vertex
// colour), lit by the scene's main light and ambient probe. It follows the demo's C/V cutaway: everything above _CutY (scene y) is
// clipped: the ground _CapLift above it (a cap mesh closes it), overhangs (vertex alpha 1: the deck) exactly at it; the far inside of
// the clipped shell is drawn as a flat cut face (_CapColor, lit as if facing up).
// DEPTH YIELD: the surface is depth-tested as if _DepthYield metres further along each view ray (its screen position is unchanged), so the
// game's own marks on the cube tops (the hex lines, the hover, the unit) stay visible where the smooth surface runs a little above them.
Shader "LedgeRPG/Lane2A20Terrain"
{
    Properties
    {
        _CutY ("Cut height in scene y", Float) = 1000000000
        _CapColor ("Cut face colour, linear", Color) = (0.26, 0.24, 0.21, 1)
        _Ambient ("Ambient strength", Float) = 1
        _DepthYield ("Depth yield in metres", Float) = 0.7
        _CapLift ("Ground cut lift in metres", Float) = 0.25
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _CutY;
                float4 _CapColor;
                float _Ambient;
                float _DepthYield;
                float _CapLift;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float4 color : COLOR; };
            Varyings vert(Attributes i)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(i.positionOS.xyz);
                float3 ray = o.positionWS - GetCameraPositionWS();
                o.positionCS = TransformWorldToHClip(o.positionWS + normalize(ray) * _DepthYield);
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.color = i.color;
                return o;
            }
            half4 frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                clip(_CutY + (i.color.a > 0.5 ? 0.0 : _CapLift) - i.positionWS.y);
                float3 n = front ? normalize(i.normalWS) : float3(0, 1, 0);
                float3 albedo = front ? i.color.rgb : _CapColor.rgb;
                Light L = GetMainLight();
                float nd = saturate(dot(n, L.direction));
                float3 col = albedo * (L.color * nd + SampleSH(n) * _Ambient);
                return half4(col, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            Cull Off
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _CutY;
                float4 _CapColor;
                float _Ambient;
                float _DepthYield;
                float _CapLift;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float over : TEXCOORD1; };
            Varyings vert(Attributes i) { Varyings o; o.positionWS = TransformObjectToWorld(i.positionOS.xyz); o.positionCS = TransformWorldToHClip(o.positionWS + normalize(o.positionWS - GetCameraPositionWS()) * _DepthYield); o.over = i.color.a; return o; }
            half frag(Varyings i) : SV_Target { clip(_CutY + (i.over > 0.5 ? 0.0 : _CapLift) - i.positionWS.y); return 0; }
            ENDHLSL
        }
    }
}
