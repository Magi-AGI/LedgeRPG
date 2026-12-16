// Round 36 part B: the Ledge Wheel overlay on the scaled body. Unlit vertex colour, drawn after the opaque ground with a polygon
// offset toward the camera, depth tested and not written: it colours copies of the drawn faces exactly where they are, never
// floats above them and never fights them for depth; whatever stands in front (the Ring, the sky stand-ins, nearer ground) still hides it.
Shader "LedgeRPG/WheelOverlay"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry+10" "IgnoreProjector" = "True" }
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Back
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; fixed4 color : COLOR; };
            v2f vert(appdata v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.color = v.color; return o; }
            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 c = i.color;
            #ifndef UNITY_COLORSPACE_GAMMA
                c.rgb = GammaToLinearSpace(c.rgb);   // the colours are given as the explorer shows them (sRGB); the project renders linear
            #endif
                return c;
            }
            ENDCG
        }
    }
}
