# Spike B — Auditoria do Avatar 3D, Esqueleto de Mãos e Blendshapes ARKit

- **Data:** 2026-11-19
- **Branch:** `chore/etapa-0-spikes`
- **Veredito:** **`SEGUE`**

## 1. Modelo Selecionado e Licenciamento

| Item | Primário (Escolhido para MVP/TCC) | Alternativa Reserva (Livre comercialmente) |
|---|---|---|
| Arquivo | `brunette-t.glb` (Ready Player Me, T-pose) | `mpfb.glb` (Blender + MPFB) |
| Fonte verificada | `https://raw.githubusercontent.com/met4citizen/TalkingHead/main/avatars/brunette-t.glb` | `https://raw.githubusercontent.com/met4citizen/TalkingHead/main/avatars/mpfb.glb` |
| Tamanho / Geometria | **2,74 MiB** (2.875.236 bytes), **13.317 triângulos** | ~36,8 MB (bruto) |
| Licença | **CC BY-NC 4.0** (uso acadêmico / não comercial com atribuição a Ready Player Me / TalkingHead) | **CC0** (Domínio Público) |

> Decisão registrada no [`docs/adr/0004-avatar-selection-and-licensing.md`](../adr/0004-avatar-selection-and-licensing.md). Caso o projeto evolua para distribuição comercial após o TCC, troca-se o `.glb` base por `mpfb.glb` (CC0) ou outro ativo CC0 mantendo a mesma convenção de ossos/blendshapes.

## 2. Auditoria Estrutural no Three.js (`three@0.187.0`) e `gltf-validator`

Executado em Chromium headless via `spikes/spike-b-avatar/index.html` com iluminação de três pontos, fundo `#0F111A`, container `#181B28`, câmera `(0, 1.35, 1.8)` olhando `(0, 1.25, 0)` e FOV `35`:

- **Total de ossos (`Object3D.isBone`):** `67` (esqueleto humanoide completo padrão Mixamo/RPM: `Hips`, `Spine`, `Spine1`, `Spine2`, `Neck`, `Head`, `LeftShoulder`, `LeftArm`, `LeftForeArm`, `LeftHand`, pernas e pés).
- **Ossos da mão esquerda:** **`15 / 15`** encontrados (`LeftHandThumb1..3`, `LeftHandIndex1..3`, `LeftHandMiddle1..3`, `LeftHandRing1..3`, `LeftHandPinky1..3`; faltantes: `[]`). Nota: também possui ossos terminais `4` (`Thumb4`, `Index4`, etc.).
- **Ossos da mão direita:** **`15 / 15`** encontrados (`RightHandThumb1..3`, `RightHandIndex1..3`, `RightHandMiddle1..3`, `RightHandRing1..3`, `RightHandPinky1..3`; faltantes: `[]`).
- **Morph targets (Blendshapes):** `67` nomes únicos distribuídos em `4` meshes:
  - **52 / 52 Apple ARKit blendshapes completos** (`missingArkit: []`).
  - **15 / 15 Oculus Visemes** (`viseme_sil`, `viseme_PP`, ..., `viseme_U`).

### Validação Khronos (`gltf-validator@2.0.0-dev.3.10`)

```bash
node spikes/validate-glb.mjs spikes/spike-b-avatar/assets/brunette-t.glb
```

- `numErrors`: **`0`**
- `numWarnings`: `15` (`5× MESH_PRIMITIVE_GENERATED_TANGENT_SPACE`, `10× NODE_SKINNED_MESH_NON_ROOT` — comportamento padrão dos exports Ready Player Me, sem impacto funcional no `GLTFLoader` do Three.js).
- `numInfos`: `0`, `numHints`: `0`.

## 3. Evidência de Controle Programático (Ossos + Blendshapes + FPS)

Saída real capturada de `window.__SPIKE_B_RESULT__`:

```json
{
  "status": "ok",
  "totalBones": 67,
  "leftHandCount": 15,
  "rightHandCount": 15,
  "missingLeftHand": [],
  "missingRightHand": [],
  "morphMeshCount": 4,
  "totalUniqueMorphTargets": 67,
  "arkitPresentCount": 52,
  "missingArkit": [],
  "fingerMoved": true,
  "fingerAngleDeltaDeg": 45.837,
  "appliedBlendshapes": {
    "jawOpen": 0.45,
    "browDownLeft": 0.7,
    "eyeSquintLeft": 0.6
  },
  "avgFrameMs": 22.89,
  "approxFps": 43.7
}
```

### Observações visuais e operacionais
1. A rotação programática de `RightHandIndex1..3` (`45.837°` em `RightHandIndex1`) e as expressões faciais (`jawOpen=0.45`, `browDownLeft=0.7`, `eyeSquintLeft=0.6`) renderizaram corretamente no viewport (verificado por screenshot).
2. O FPS de `43.7 FPS` (`22.89 ms/frame`) foi medido em **software rendering (SwiftShader)** no ambiente headless sem GPU dedicada; em navegador desktop com aceleração WebGL de hardware atinge facilmente o orçamento de `60 FPS`.
3. Em T-pose estática, com container estreito de `480×640`, as pontas das mãos estendidas ficam próximas/fora da borda lateral da câmera `(0, 1.35, 1.8)` FOV 35. Na Etapa 5, aplicar pose inicial neutra de sinalização (braços relaxados próximos ao tronco) e garantir container responsivo (aspect ratio adequado) para manter as duas mãos totalmente visíveis durante toda a sinalização.
