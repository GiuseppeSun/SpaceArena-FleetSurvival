Shader "Fleet/FleetWarp"
{
 SubShader
 {
  Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-20" }
  Pass
  {
   Cull Off
   ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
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
    float2 screen=GetNormalizedScreenSpaceUV(i.pos);
    float d=dot(i.uv,i.uv);
    float mask=saturate(1-d);
    float2 shift=i.uv*mask*(0.012+0.006*sin(22*d));
    return half4(SampleSceneColor(saturate(screen+shift)),mask*i.color.a);
   }
   ENDHLSL
  }
 }
}
