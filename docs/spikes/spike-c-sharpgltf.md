# Spike C — Rigging e Exportação `.glb` em C# com `SharpGLTF.Toolkit`

- **Data:** 2026-11-19
- **Branch:** `chore/etapa-0-spikes`
- **Veredito:** **`SEGUE`**

## 1. Stack e Configuração Confirmada

- **Projeto:** `spikes/spike-c-sharpgltf/SpikeC.SharpGltf.csproj`
- **SDK / Runtime:** `.NET 10.0.403` (`<TargetFramework>net10.0</TargetFramework>`)
- **Rigidez de compilação:** `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, `<Nullable>enable</Nullable>`
- **Biblioteca:** `SharpGLTF.Toolkit` versão **`1.0.7`**

## 2. O Que Foi Construído (`spikes/spike-c-sharpgltf/Program.cs`)

1. Hierarquia de ossos via `NodeBuilder`: `RootBone` (`(0, 0, 0)`) → filho `RotatingBone` (`(0, 0.5, 0)`).
2. Canal de animação de rotação via `NodeBuilder.UseRotation("BoneRotation").WithPoint(...)`:
   - `t = 0.0 s`: `Quaternion.Identity`
   - `t = 0.5 s`: `Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f))` (`90°` em Z)
   - `t = 1.0 s`: `Quaternion.Identity`
3. Malha skinned articulada (`MeshBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4>`) vinculada aos dois ossos (`AddSkinnedMesh(mesh, Matrix4x4.Identity, rootBone, rotatingBone)`) e exportada com `scene.ToGltf2().SaveGLB(...)`.

## 3. Evidências Executáveis

### 3.1 Compilação e Geração em .NET

```bash
dotnet run --no-restore --project spikes/spike-c-sharpgltf/SpikeC.SharpGltf.csproj
```

Saída real (zero warnings, zero erros):

```text
Generated: /home/gabriel/Downloads/SignBridge/spikes/spike-c-sharpgltf/out/rotating-bone.glb
Bytes: 4020
Nodes: 3 [RootBone, RotatingBone, ]
Skins: 1
Animations: 1
  Animation 'BoneRotation': duration=1,00s, channels=1
```

### 3.2 Validação contra Schema glTF 2.0 (`gltf-validator@2.0.0-dev.3.10`)

```bash
node spikes/validate-glb.mjs spikes/spike-c-sharpgltf/out/rotating-bone.glb
```

Saída real:

```json
{
  "file": "spikes/spike-c-sharpgltf/out/rotating-bone.glb",
  "mimeType": "model/gltf-binary",
  "validatorVersion": "2.0.0-dev.3.10",
  "numErrors": 0,
  "numWarnings": 0,
  "numInfos": 0,
  "numHints": 0,
  "issues": [],
  "info": {
    "generator": "SharpGLTF 1.0.0+acbc151e70d65ceb8bec24fa95f0067d0e5ed933",
    "version": "2.0",
    "animationCount": 1,
    "totalTriangleCount": 20
  }
}
```

### 3.3 Carregamento e Reprodução no Three.js (`three@0.187.0`)

Executado em Chromium via `spikes/spike-c-sharpgltf/viewer.html` usando `GLTFLoader` + `AnimationMixer`:

```json
{
  "status": "ok",
  "animationCount": 1,
  "clipName": "BoneRotation",
  "clipDurationSec": 1,
  "rootBoneFound": true,
  "rotatingBoneFound": true,
  "angleAtHalfSecDeg": 90,
  "rotationVerified90Deg": true
}
```

## 4. Conclusão

`SharpGLTF.Toolkit 1.0.7` gera arquivos `.glb` 100% conformes ao padrão Khronos glTF 2.0 (zero erros e zero avisos), compatíveis diretamente com `GLTFLoader` e `AnimationMixer` do `three@0.187.0`. O pipeline C# → `.glb` → Three.js está validado para a Etapa 5 (`SignBridge.Rigging3D`) e Etapa 7 (`/api/training`).
