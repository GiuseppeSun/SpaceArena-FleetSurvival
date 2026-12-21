Shader "Fleet/FleetGlow"
{
 SubShader
 {
  Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }
  Pass
  {
   Cull Off
   Blend SrcAlpha One ZWrite Off
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   struct Input { float3 pos:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; };
   struct Output { float4 pos:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; };
   Output vert(Input i) {
    Output o;
    o.pos=TransformObjectToHClip(i.pos);
    o.color=i.color;
    o.uv=i.uv;
    return o;
   }
   half4 frag(Output i):SV_Target {
    float d=dot(i.uv,i.uv);
    float core=exp2(-d*95);
    return half4(i.color.rgb*(exp2(-d*6)*.67+core)+core*.68,i.color.a);
   }
   ENDHLSL
  }
 }
}
