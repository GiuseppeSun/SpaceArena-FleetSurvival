Shader "Fleet/FleetInk"
{
 SubShader
 {
  Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+10" }
  Pass
  {
   Cull Off
   ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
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
    return i.color;
   }
   ENDHLSL
  }
 }
}
