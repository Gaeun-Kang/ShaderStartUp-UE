Shader "Custom/Flocking/SkinnedUnlit"
{
    Properties
    {
        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.5
        [Toggle(_FRAME_INTERPOLATION)] _FrameInterpolation("Frame Interpolation", Float) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }
        LOD 100

        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5

            #pragma vertex vert
            #pragma fragment frag

            #pragma shader_feature_local _FRAME_INTERPOLATION
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:ConfigureProcedural

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // ----------------------------------------------------
            // Boid 구조체: C# / Compute Shader와 반드시 동일한 48바이트 레이아웃
            // ----------------------------------------------------
            struct Boid
            {
                float3 position;
                float _pad0;
                float3 direction;
                float _pad1;
                float noise_offset;
                float frame;
                float2 _pad2;
            };

         
            StructuredBuffer<Boid> boidsBuffer;
            StructuredBuffer<float4> vertexAnimation;
  

            int numOfFrames;
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            float4 _BaseMap_ST;
            float4 _BaseColor;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                uint vertexID     : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // ----------------------------------------------------
            // GPU Instancing: 인스턴스별 Object->World 행렬을 직접 구성
            // boid.position / boid.direction을 이용해 위치 + 바라보는 방향(rotation)을 만듭니다.
            // ----------------------------------------------------
            void ConfigureProcedural()
            {
            #if defined(UNITY_PROCEDURAL_INSTANCING_ENABLED)
                Boid boid = boidsBuffer[unity_InstanceID];

                float3 pos = boid.position;
                float3 fwd = boid.direction;

                // direction 벡터가 0에 가까우면 정규화 시 NaN 발생 위험이 있어 안전장치
                float len = length(fwd);
                fwd = (len > 0.0001) ? (fwd / len) : float3(0, 0, 1);

                float3 up = float3(0, 1, 0);
                // fwd와 up이 평행하면 cross가 0벡터가 되어 깨지는 것 방지
                if (abs(dot(fwd, up)) > 0.999)
                    up = float3(1, 0, 0);

                float3 right = normalize(cross(up, fwd));
                up = cross(fwd, right);

                unity_ObjectToWorld = float4x4(
                    right.x, up.x, fwd.x, pos.x,
                    right.y, up.y, fwd.y, pos.y,
                    right.z, up.z, fwd.z, pos.z,
                    0,       0,    0,     1
                );

                unity_WorldToObject = unity_ObjectToWorld;
                unity_WorldToObject._14_24_34 *= -1;
                unity_WorldToObject._11_22_33 = 1.0f / unity_WorldToObject._11_22_33;
            #endif
            }

            // ----------------------------------------------------
            // Vertex Animation: 원본 메쉬의 positionOS를
            // 베이크된 vertexAnimation 버퍼의 해당 frame 정점으로 통째로 교체
            // ----------------------------------------------------
            float3 SampleVertexAnimation(uint vertexID, Boid boid)
            {
                int frame0 = ((int)boid.frame) % numOfFrames;
                if (frame0 < 0) frame0 += numOfFrames; // 음수 방지 안전장치

            #if defined(_FRAME_INTERPOLATION)
                int frame1 = (frame0 + 1) % numOfFrames;
                float t = frac(boid.frame);
                float3 p0 = vertexAnimation[(vertexID * numOfFrames) + frame0].xyz;
                float3 p1 = vertexAnimation[(vertexID * numOfFrames) + frame1].xyz;
                return lerp(p0, p1, t);
            #else
                return vertexAnimation[(vertexID * numOfFrames) + frame0].xyz;
            #endif
            }

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionOS = input.positionOS.xyz;
                float3 normalOS = input.normalOS;

            #if defined(UNITY_PROCEDURAL_INSTANCING_ENABLED)
                Boid boid = boidsBuffer[unity_InstanceID];
                // [핵심] 원본 메쉬 vertex position을 VAT 버퍼의 애니메이션된 position으로 교체
                positionOS = SampleVertexAnimation(input.vertexID, boid);
                // 참고: normal까지 정확히 재계산하려면 인접 정점으로 외적해야 하지만,
                // 우선 동작 확인 목적이므로 원본 normal을 그대로 사용합니다.
            #endif

                float3 positionWS = TransformObjectToWorld(positionOS);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.normalWS = TransformObjectToWorldNormal(normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);

                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 albedo = tex.rgb * _BaseColor.rgb;

                // 아주 단순한 directional lighting (Unlit이지만 형태 구분을 위해 최소한의 음영)
                float3 lightDir = normalize(float3(0.5, 1.0, 0.3));
                float ndotl = saturate(dot(normalize(input.normalWS), lightDir)) * 0.5 + 0.5;

                return half4(albedo * ndotl, tex.a * _BaseColor.a);
            }
            ENDHLSL
        }
    }
}