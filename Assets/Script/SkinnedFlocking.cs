using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class SkinnedFlocking : MonoBehaviour
{
    // 구조체 메모리 레이아웃: 12 * sizeof(float) = 48 Bytes

 
    public struct Boid
    {
        public Vector3 position;      // 12 bytes
        public float _pad0;           // 4 bytes
        public Vector3 direction;     // 12 bytes
        public float _pad1;           // 4 bytes
        public float noise_offset;    // 4 bytes
        public float frame;           // 4 bytes
        public Vector2 _pad2;         // 8 bytes

        public Boid(Vector3 pos, Vector3 dir, float offset)
        {
            position.x = pos.x;
            position.y = pos.y;
            position.z = pos.z;
            direction.x = dir.x;
            direction.y = dir.y;
            direction.z = dir.z;
            noise_offset = offset;
            frame = 0f;
            _pad0 = 0f;
            _pad1 = 0f;
            _pad2 = Vector2.zero;
        }
    }

    [Header("Graphics & Compute Settings")]
    public ComputeShader shader;
    public Material boidMaterial;
    public GameObject boidObject;
    public AnimationClip animationClip;

    [Header("Simulation Parameters")]
    public int boidsCount = 1000;
    public float spawnRadius = 10f;
    public Transform target;
    public float rotationSpeed = 1f;
    public float boidSpeed = 1f;
    public float neighbourDistance = 1f;
    public float boidSpeedVariation = 1f;
    public float boidFrameSpeed = 10f;
    public bool frameInterpolation = true;

    // 내부 관리 변수
    private SkinnedMeshRenderer boidSMR;
    public Animator animator; // 테스트를 위해 하이어라키에서 직접 연결 가능하도록 허용
    private Mesh boidMesh;
    private int kernelHandle;
    private int numOfFrames;
    private int groupSizeX;
    private int numOfBoids;

    // GPU 버퍼 및 파라미터
    private ComputeBuffer boidsBuffer;
    private ComputeBuffer vertexAnimationBuffer;
    private GraphicsBuffer argsBuffer;
    private RenderParams renderParams;
    private Boid[] boidsArray;

    void Start()
    {
        kernelHandle = shader.FindKernel("CSMain");

        // [컴포넌트 바인딩 및 메쉬 캐싱] - 최상단 고정
        boidSMR = boidObject.GetComponentInChildren<SkinnedMeshRenderer>();
        if (boidSMR == null)
        {
            Debug.LogError("boidObject 하위에 SkinnedMeshRenderer가 존재하지 않습니다.");
            return;
        }
        boidMesh = boidSMR.sharedMesh;

        if (animator == null)
        {
            animator = boidObject.GetComponentInChildren<Animator>();
        }

        // 스레드 그룹 크기 계산
        uint x;
        shader.GetKernelThreadGroupSizes(kernelHandle, out x, out _, out _);
        groupSizeX = Mathf.CeilToInt((float)boidsCount / (float)x);
        numOfBoids = groupSizeX * (int)x;

  
        // 1. 애니메이션 버퍼를 먼저 베이킹하여 'numOfFrames' 값을 확보
        GenerateSkinnedAnimationForGPUBuffer();
        
        // 2. 보이드 배열을 생성
        InitBoids();
        
        // 3. 완벽히 채워진 수치들(numOfFrames 포함)을 셰이더와 버퍼에 셋팅
        InitShader();

        // 인드라이렉트 렌더 파라미터 구성
        renderParams = new RenderParams(boidMaterial);
        renderParams.worldBounds = new Bounds(Vector3.zero, Vector3.one * 1000f);
    }

    void InitBoids()
    {
        boidsArray = new Boid[numOfBoids];

        for (int i = 0; i < numOfBoids; i++)
        {
            Vector3 pos = transform.position + Random.insideUnitSphere * spawnRadius;
            Quaternion rot = Quaternion.Slerp(transform.rotation, Random.rotation, 0.3f);
            float offset = Random.value * 1000.0f;

            boidsArray[i] = new Boid(pos, rot * Vector3.forward, offset);
        }
    }

    void InitShader()
    {
        // 1. Indirect Arguments 버퍼 할당
        argsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 1, GraphicsBuffer.IndirectDrawIndexedArgs.size);
        GraphicsBuffer.IndirectDrawIndexedArgs[] argsData = new GraphicsBuffer.IndirectDrawIndexedArgs[1];
        argsData[0].indexCountPerInstance = boidMesh.GetIndexCount(0);
        argsData[0].instanceCount = (uint)numOfBoids;
        argsBuffer.SetData(argsData);

        // 2. StructuredBuffer 세팅
        boidsBuffer = new ComputeBuffer(numOfBoids, 12 * sizeof(float));
        boidsBuffer.SetData(boidsArray);

        // 3. Compute Shader 상수 및 버퍼 맵핑 
        shader.SetFloat("rotationSpeed", rotationSpeed);
        shader.SetFloat("boidSpeed", boidSpeed);
        shader.SetFloat("boidSpeedVariation", boidSpeedVariation);
        if (target != null) shader.SetVector("flockPosition", target.transform.position);
        shader.SetFloat("neighbourDistance", neighbourDistance);
        shader.SetFloat("boidFrameSpeed", boidFrameSpeed);
        shader.SetInt("boidsCount", numOfBoids);
        shader.SetInt("numOfFrames", numOfFrames); 
        shader.SetBuffer(kernelHandle, "boidsBuffer", boidsBuffer);

        // 4. 머티리얼 전역 버퍼 및 키워드 설정
        boidMaterial.SetBuffer("boidsBuffer", boidsBuffer);
        boidMaterial.SetInt("numOfFrames", numOfFrames);

        UpdateKeyword();
    }

    void Update()
    {
        if (target != null) shader.SetVector("flockPosition", target.transform.position);

        shader.SetFloat("time", Time.time);
        shader.SetFloat("deltaTime", Time.deltaTime);

        shader.Dispatch(kernelHandle, groupSizeX, 1, 1);
        Graphics.RenderMeshIndirect(renderParams, boidMesh, argsBuffer);

            Boid[] debugArray = new Boid[numOfBoids];
            boidsBuffer.GetData(debugArray);
            for (int i = 0; i < Mathf.Min(20, numOfBoids); i++)
            {
                Debug.Log($"Boid {i}: frame={debugArray[i].frame:F2}, pos={debugArray[i].position}, noise_offset={debugArray[i].noise_offset:F1}");
            }
        

    }

    private void GenerateSkinnedAnimationForGPUBuffer()
    {
        if (animationClip == null)
        {
            Debug.LogError("AnimationClip 세팅이 누락되었습니다.");
            return;
        }

        Mesh bakedMesh = new Mesh();
        numOfFrames = Mathf.Max(2, Mathf.RoundToInt(animationClip.frameRate * animationClip.length));

        var vertexCount = boidMesh.vertexCount;

        vertexAnimationBuffer = new ComputeBuffer(vertexCount * numOfFrames, 16);
        Vector4[] vertexAnimationData = new Vector4[vertexCount * numOfFrames];

        for (int i = 0; i < numOfFrames; i++)
        {
            float normalizedTime = (float)i / (float)numOfFrames;

            //  Animator.Play + Animator.Update(0f) 대신
            // AnimationClip.SampleAnimation으로 클립을 직접 샘플링 
            // Animator Controller의 상태/전환 타이밍에 의존 x
            animationClip.SampleAnimation(boidObject, normalizedTime * animationClip.length);

            boidSMR.BakeMesh(bakedMesh);

            //bakedMesh.vertices는 호출마다 배열을 복사하므로 루프 밖에서 한 번만 받기 
            Vector3[] verts = bakedMesh.vertices;
            for (int j = 0; j < vertexCount; j++)
            {
                Vector4 vertex = verts[j];
                vertex.w = 1f;

                vertexAnimationData[(j * numOfFrames) + i] = vertex;
            }
        }

        vertexAnimationBuffer.SetData(vertexAnimationData);
        boidMaterial.SetBuffer("vertexAnimation", vertexAnimationBuffer);

        boidObject.SetActive(false);
        Destroy(bakedMesh);
    }

    private void UpdateKeyword()
    {
        if (frameInterpolation)
        {
            if (!boidMaterial.IsKeywordEnabled("FRAME_INTERPOLATION"))
                boidMaterial.EnableKeyword("FRAME_INTERPOLATION");
        }
        else
        {
            if (boidMaterial.IsKeywordEnabled("FRAME_INTERPOLATION"))
                boidMaterial.DisableKeyword("FRAME_INTERPOLATION");
        }
    }

    void OnDestroy()
    {
        if (boidsBuffer != null) { boidsBuffer.Release(); boidsBuffer = null; }
        if (argsBuffer != null) { argsBuffer.Release(); argsBuffer = null; }
        if (vertexAnimationBuffer != null) { vertexAnimationBuffer.Release(); vertexAnimationBuffer = null; }
    }
}