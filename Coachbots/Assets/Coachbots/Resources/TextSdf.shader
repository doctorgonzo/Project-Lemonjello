// Text: signed-distance-field glyphs with screen-space antialiasing, so letters stay sharp at any size,
// plus a faint glow from the same distance field. Drawn by the text camera after bloom.
// uv.xy = atlas position, uv.z = glow strength (0 = none).
Shader "Coachbots/TextSdf"
{
    Properties
    {
        _MainTex ("Atlas", 2D) = "black" {}
        _GlowAlpha ("Glow alpha at strength 1", Float) = 0.22
        _GlowWidth ("Glow width (distance-field units)", Float) = 0.3
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float _GlowAlpha;
                float _GlowWidth;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float4 uv : TEXCOORD0; };
            struct Varyings { float4 positionHCS : SV_POSITION; float4 color : COLOR; float4 uv : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionHCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                if (i.uv.w > 0.5) return i.color; // solid backdrop panel
                float d = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv.xy).a;
                float aa = max(fwidth(d) * 0.75, 1e-4);
                float core = smoothstep(0.5 - aa, 0.5 + aa, d);
                float glow = smoothstep(0.5 - _GlowWidth, 0.5, d);
                glow = glow * glow * saturate(_GlowAlpha * i.uv.z);
                float a = max(core, glow) * i.color.a;
                return half4(i.color.rgb, a);
            }
            ENDHLSL
        }
    }
}
