# 조명 오브젝트 Emission 가이드

> 기준: Unity 6000.5 / URP 17.5 (`Universal Render Pipeline/Lit`)

## 1. Emission이란
- 머티리얼이 **스스로 빛나 보이게** 하는 값. 표면 색에 더해져 그림자·조명과 무관하게 밝게 렌더링됨.
- **그 자체로는 주변을 비추지 않음.** 주변을 밝히려면 아래 중 하나가 필요함.
  - Light 컴포넌트를 함께 배치 (실시간, 가장 확실)
  - GI(라이트맵/라이트 프로브)에 Emission 기여 설정 (베이크 필요)
- 번짐(빛 번짐/Glow)은 Emission이 아니라 **Bloom 포스트 프로세싱**이 만듦.

## 2. 머티리얼 설정 (URP Lit)
1. 머티리얼 Inspector → `Emission` 체크
2. `Emission Map`: 빛날 영역 텍스처 (없으면 전체가 빛남)
3. `Emission Color`: **HDR 색상**. `Intensity` 값으로 1 이상 밝기 지정
4. `Global Illumination` 드롭다운
   - `None`: GI에 기여 안 함
   - `Realtime`: Enlighten 실시간 GI에 기여 (Enlighten 사용 시에만 의미)
   - `Baked`: 라이트맵 베이크 시 주변을 비춤 (오브젝트가 Static이어야 함)

## 3. 빛나 보이게 만드는 조합
| 목적 | 필요한 것 |
|---|---|
| 램프 갓/전구가 밝게 보임 | Emission 켜기 + Intensity 1 이상 |
| 주변에 빛 번짐 | Volume에 **Bloom** + 카메라 `Post Processing` 켜기 + Intensity를 Bloom `Threshold`(기본 0.9)보다 높게 |
| 주변 벽·바닥이 밝아짐 (실시간) | **Point/Spot Light** 자식으로 배치 |
| 주변이 밝아짐 (정적) | GI `Baked` + Static + Lighting 창에서 베이크 |

- URP Asset의 `HDR` 옵션이 꺼져 있으면 1 초과 값이 잘려 Bloom이 약해짐.

## 4. 런타임에서 켜고 끄기 (스크립트)
```csharp
static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

[SerializeField] Renderer lampRenderer;
[SerializeField] Light lampLight;
[SerializeField, ColorUsage(false, true)] Color onColor = Color.white * 4f;

MaterialPropertyBlock block;

public void SetOn(bool on)
{
    block ??= new MaterialPropertyBlock();
    lampRenderer.GetPropertyBlock(block);
    block.SetColor(EmissionColorId, on ? onColor : Color.black);
    lampRenderer.SetPropertyBlock(block);
    lampLight.enabled = on;
}
```

### 함정
- 머티리얼에서 Emission을 **한 번도 켜지 않으면** `_EMISSION` 키워드가 빠져 빌드에서 셰이더 변형이 제거됨 → 런타임에 색만 바꿔도 안 빛남. 에디터에서 켜 두고 색을 검정으로 두는 방식 권장.
- `renderer.material` 접근은 머티리얼을 복제함(메모리·배칭 손해). 개별 제어는 `MaterialPropertyBlock` 사용. 단, MPB는 SRP Batcher 호환을 깨므로 램프 수가 많으면 머티리얼 2개(On/Off)를 교체하는 방식도 고려.
- 런타임에 Emission을 바꿔도 **베이크된 GI는 갱신 안 됨.** 깜빡이는/켜고 끄는 조명은 Light 컴포넌트로 주변을 비출 것.
- 네트워크 동기화가 필요하면 켜짐 상태(bool)만 동기화하고, 시각 처리는 위 `SetOn`을 각 클라에서 호출.

## 5. 체크리스트
- [ ] 머티리얼 Emission 체크, HDR Intensity 설정
- [ ] 주변을 비춰야 하면 Light 컴포넌트 추가
- [ ] 번짐 필요 시 Volume Bloom + 카메라 Post Processing
- [ ] 런타임 토글 대상이면 `_EMISSION` 키워드 유지 확인
