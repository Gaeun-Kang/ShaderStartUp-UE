# Folding Birding : Compute Shader Boids

> **Folding Birding** 서브 컨텐츠로 개발되었던 GPU 기반 Boids(군집) 시뮬레이션입니다.
> 1만 마리의 애니메이션 새를 Compute Shader + `Graphics.RenderMeshIndirect`로 연산·렌더링

📝 개발 기록: [[Project] Folding Birding : Compute Shader Boids 개발](https://hungrykang.tistory.com/83)

<!-- 데모 영상/GIF를 여기에 추가하세요 -->
<!-- ![demo](Docs/demo.gif) -->

---

## ✨ 주요 특징

- **Compute Shader 기반 Boids 연산** — 분리(Separation) · 정렬(Alignment) · 응집(Cohesion) + 타겟 추적을 GPU에서 병렬 처리
- **Indirect Instancing 렌더링** — `Graphics.RenderMeshIndirect`로 단 한 번의 호출에 전체 개체를 그림
- **GPU 버텍스 애니메이션 (VAT 방식)** — Skinned Mesh의 날갯짓 애니메이션을 시작 시 `StructuredBuffer`로 베이킹하고, 개체마다 다른 프레임을 재생
- **프레임 보간** — 인접 애니메이션 프레임 사이를 선형 보간해 부드러운 움직임 표현
- **개체별 속도 변화** — 노이즈 기반으로 개체마다 속도가 달라지고, 속도에 맞춰 날갯짓 속도도 함께 변함

## 📊 성능

| 조건 | 결과 |
| --- | --- |
| Boid 10,000개 | Batch **5**, Render Thread **3.2 ~ 4 ms** |

---

## 🏗 구현 구조

CPU는 최초 버퍼를 GPU에 전달한 뒤 **Dispatch와 렌더링 신호만** 담당하고,
GPU가 **Boid 연산 · 변환 행렬 계산 · 렌더링**을 모두 처리합니다.
애니메이션 적용을 위해 Compute Shader 연산에 애니메이션 클립의 **Frame 변수**를 추가


### 1. CPU — `SkinnedFlocking.cs`

| 단계 | 역할 |
| --- | --- |
| `GenerateSkinnedAnimationForGPUBuffer()` | `AnimationClip.SampleAnimation` → `SkinnedMeshRenderer.BakeMesh`로 프레임별 정점 위치를 구워 `vertexAnimation` 버퍼(`vertexCount × numOfFrames`)에 저장 |
| `InitBoids()` | 스폰 반경 내 랜덤 위치·방향·노이즈 오프셋으로 `Boid[]` 생성 |
| `InitShader()` | Indirect Args 버퍼, `boidsBuffer` 생성 후 Compute Shader / Material에 바인딩 |
| `Update()` | `flockPosition`, `time`, `deltaTime` 갱신 → `Dispatch` → `RenderMeshIndirect` |

### 2. GPU — `SkinnedFlocking.compute`

`[numthreads(256,1,1)]` 커널 하나가 Boid 1개를 담당합니다.

1. 노이즈로 개체별 속도 계산 (`velocity`는 하한 `0.2` 보장 → 멈춤 방지)
2. `neighbourDistance` 안의 이웃에 대해
   - **Separation** : 가까울수록 강하게 밀어냄
   - **Alignment** : 이웃 방향 평균
   - **Cohesion** : 이웃 중심점 방향
3. 타겟(`flockPosition`) 방향을 더해 최종 방향 결정, 이웃이 없으면 타겟 방향으로만 이동
4. `exp(-rotationSpeed * deltaTime)` 기반 보간으로 부드럽게 회전 후 위치 이동
5. 이동 속도에 비례해 애니메이션 `frame`을 누적 (`numOfFrames`로 순환)

### 3. GPU — `SkinnedUnlit.shader` (URP)

- `#pragma instancing_options procedural:ConfigureProcedural`
  - `unity_InstanceID`로 `boidsBuffer`를 읽어 `position`/`direction`으로 `unity_ObjectToWorld` 행렬을 직접 구성
  - 방향 벡터가 0이거나 up 벡터와 평행할 때의 NaN을 예외 처리
- `SampleVertexAnimation`
  - `SV_VertexID`와 Boid의 `frame`으로 `vertexAnimation`을 샘플링해 원본 정점 위치를 교체
  - `_FRAME_INTERPOLATION` 활성화 시 `frame0 ↔ frame1` 선형 보간
- 간단한 Half-Lambert 형태의 고정 방향광으로 음영 표현

### Boid 메모리 레이아웃 (48 Bytes)

C#, Compute Shader, Vertex Shader 세 곳에서 **반드시 동일한 레이아웃**을 사용합니다.
16바이트 정렬을 위해 패딩을 넣었습니다.

```hlsl
struct Boid
{
    float3 position;     // 12
    float  _pad0;        // 4
    float3 direction;    // 12
    float  _pad1;        // 4
    float  noise_offset; // 4
    float  frame;        // 4
    float2 _pad2;        // 8
};
```

---

## ✅ Check Point

**Instancing을 지원하는 Material인가?**
지원하지 않는 머티리얼은 `SV_InstanceID`와 `StructuredBuffer`를 참조하는 로직이 없으므로 GPU가 개체를 그릴 수 없습니다.
반드시 `Custom/Flocking/SkinnedUnlit` 셰이더를 사용하는 머티리얼(`SkinnedMatUnlit`)을 연결하고, **Enable GPU Instancing**을 켜 주세요.

---

## 🛠 개발 환경

- **Unity** 6000.4.2f1 (Unity 6)
- **URP** 17.4.0
- **Input System** 1.19.0
- Shader Model 4.5 이상 (Compute Shader / StructuredBuffer 지원 플랫폼)


## 🚀 실행 방법

1. Unity 6000.4.2f1 이상으로 프로젝트를 엽니다.
2. `Assets/Scene/ComputeBoidScene.unity`를 엽니다.
3. `SkinnedFlocking` 컴포넌트에 다음 항목이 연결되어 있는지 확인합니다.
   - `Shader` : `SkinnedFlocking.compute`
   - `Boid Material` : `SkinnedMatUnlit`
   - `Boid Object` : `SkinnedMeshRenderer`가 있는 새 모델
   - `Animation Clip` : 날갯짓 클립
   - `Target` : 무리가 따라갈 Transform
4. Play 후 `Target`을 움직이면 무리가 따라옵니다.

## ⚙️ 주요 파라미터

| 파라미터 | 기본값 | 설명 |
| --- | --- | --- |
| `boidsCount` | 1000 | 개체 수 (256 단위로 올림 처리) |
| `spawnRadius` | 10 | 초기 스폰 반경 |
| `rotationSpeed` | 1 | 방향 전환 속도 |
| `boidSpeed` | 1 | 기본 이동 속도 |
| `boidSpeedVariation` | 1 | 개체별 속도 편차 (노이즈 기반) |
| `neighbourDistance` | 1 | 이웃으로 인식하는 거리 |
| `boidFrameSpeed` | 10 | 이동 속도 대비 날갯짓 재생 속도 |
| `frameInterpolation` | true | 애니메이션 프레임 간 보간 여부 |

---

## 🔧 트러블슈팅 기록

| 문제 | 원인 | 해결 |
| --- | --- | --- |
| 일부 Boid가 이동·애니메이션 모두 멈춤 | `boidSpeedVariation ≥ 1`이면 `velocity`가 0/음수가 됨 | `max(0.2, …)`로 속도 하한선 설정 |
| 짧은 클립에서 애니메이션 전체가 멈춤 | `ClosestPowerOfTwo`로 `numOfFrames`가 1로 붕괴 | StructuredBuffer는 2의 거듭제곱이 필요 없으므로 제거, 최소 2프레임 보장 |
| 매 프레임 같은/엉뚱한 포즈가 베이킹됨 | `Animator.Play` + `Update(0f)`가 컨트롤러 상태·전환 타이밍에 의존 | `AnimationClip.SampleAnimation`으로 클립을 직접 샘플링 |
| 셰이더에 `numOfFrames`가 0으로 전달됨 | 베이킹 전에 셰이더를 초기화 | 베이킹 → Boid 생성 → 셰이더 초기화로 순서 변경 |
| 무리가 시작하자마자 타겟으로 뭉침 | `cohesion`을 `flockPosition`으로, `nearbyCount`를 1로 초기화 | 0으로 초기화하고 이웃이 없을 때만 타겟 방향으로 유도 |

## 📌 향후 개선 사항

- **이웃 탐색 최적화** — 현재 모든 개체를 순회하는 O(N²) 구조. Spatial Hashing / Grid 기반 탐색으로 개체 수 확장
- **노멀 애니메이션** — 현재 원본 노멀을 그대로 사용. 노멀도 함께 베이킹해 정확한 음영 표현
- **Folding Birding 본 컨텐츠와의 연동**

## 📚 참고 자료

- [NikLever / Unity-URP-Cookbook](https://github.com/NikLever/Unity-URP-Cookbook) — 이 프로젝트는 Unity에서 제공하는 URP 자료를 토대로 제작되었습니다.
- [Boids — Craig Reynolds](https://www.red3d.com/cwr/boids/)
