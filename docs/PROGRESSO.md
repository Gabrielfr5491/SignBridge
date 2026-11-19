# Progresso do Projeto — SignBridge 3D

Última atualização: **2026-11-19** · Branch atual: **`chore/etapa-0-spikes`**

## Quadro Geral das Etapas

| Etapa | Branch | Camada | Status | Evidência / Commit |
|---|---|---|---|---|
| **0. Descoberta e Spikes de Risco** | `chore/etapa-0-spikes` | MVP | **Concluída** (aguardando confirmação do usuário) | [`docs/spikes/`](spikes/) · [`docs/adr/`](adr/) |
| 1. Fundação, contratos e qualidade automática | `feat/etapa-1-fundacao` | MVP | Pendente | — |
| 2. Walking skeleton ponta a ponta | `feat/etapa-2-esqueleto` | MVP | Pendente | — |
| 3. Motor matemático espacial em TDD | `feat/etapa-3-matematica` | MVP | Pendente | — |
| 4. Pivô Semântico, regionalismos e datilologia | `feat/etapa-4-pivo` | MVP/V1 | Pendente | — |
| 5. Avatar 3D, rigging e Via 2 | `feat/etapa-5-avatar` | MVP | Pendente | — |
| 6. IA e Via 1 (sinal → voz e texto) | `feat/etapa-6-ia` | MVP/V1 | Pendente | — |
| 7. Estúdio `/training` e tutor biomecânico | `feat/etapa-7-estudio` | V1 | Pendente | — |
| 8. Via 3, sala WebRTC e triagem médica | `feat/etapa-8-sala` | V1/V2 | Pendente | — |
| 9. Qualidade, desempenho, acessibilidade e validação | `feat/etapa-9-qualidade` | Todas | Pendente | — |
| 10. Deploy, documentação e material da banca | `feat/etapa-10-entrega` | Todas | Pendente | — |

---

## Resumo da Etapa 0 (Spikes e Decisões)

| Spike | Veredito | Evidência Principal | Relatório |
|---|---|---|---|
| **A — Visão no Worker** | **`SEGUE`** | `@mediapipe/tasks-vision@1.2.3` (`HolisticLandmarker`, `useModule=true`) em Module Web Worker + `OffscreenCanvas`: `detectP50Ms=14,55 ms`, `detectP95Ms=21,71 ms` (~65,5 FPS steady-state em `GPU`) e `detectP50Ms=29,40 ms` (~34,4 FPS steady-state em `CPU`) | [`spike-a-mediapipe-worker.md`](spikes/spike-a-mediapipe-worker.md) |
| **B — Avatar 3D** | **`SEGUE`** | `brunette-t.glb` (CC BY-NC 4.0, 2,74 MiB): `67` ossos, **`15/15` ossos/mão**, **`52/52` ARKit blendshapes**, `0` erros no `gltf-validator`, dedo rotacionado `45,837°` + morph targets aplicados no Three.js (`~43,7 FPS` em software rendering) | [`spike-b-avatar.md`](spikes/spike-b-avatar.md) |
| **C — Rigging em C#** | **`SEGUE`** | `SharpGLTF.Toolkit@1.0.7` (.NET 10, `TreatWarningsAsErrors=true`) gerou `rotating-bone.glb` (4.020 bytes) com **`0` erros e `0` avisos** no Khronos `gltf-validator`; rotação exata de `90°` confirmada em `AnimationMixer` no Three.js | [`spike-c-sharpgltf.md`](spikes/spike-c-sharpgltf.md) |
| **D — Datasets & Vocabulário** | **`SEGUE COM PLANO B PREVISTO`** | Inventário verificado (`MINDS-Libras` CC BY 4.0 LIVE, `ASL Citizen` LIVE, `MALTA-LIBRAS` LIVE, `SignBank/Corpus UFSC` LIVE; `INES`/`V-LIBRASIL` fora do ar); **40 `ConceptId`s** definidos com itens linguísticos marcados como `PENDENTE_VALIDACAO` (Regra #4) | [`spike-d-datasets-vocab.md`](spikes/spike-d-datasets-vocab.md) |

### ADRs Registrados na Etapa 0
- [`0001-runtime-and-library-versions.md`](adr/0001-runtime-and-library-versions.md)
- [`0002-coordinate-system-and-mirroring.md`](adr/0002-coordinate-system-and-mirroring.md)
- [`0003-database-and-semantic-pivot.md`](adr/0003-database-and-semantic-pivot.md)
- [`0004-avatar-selection-and-licensing.md`](adr/0004-avatar-selection-and-licensing.md)
- [`0005-privacy-lgpd-and-medical-triage-ethics.md`](adr/0005-privacy-lgpd-and-medical-triage-ethics.md)

---

## Decisões / Pendências Abertas para o Usuário (Antes da Etapa 1)

1. **Data da banca:** definir a data para transformar a seção 8 do plano em cronograma com datas exatas e avaliar eventual necessidade da ordem de corte.
2. **SDK .NET:** apenas **`.NET 10.0.403`** (LTS) está instalado localmente (nenhum SDK 8 ou 9). Confirmar se seguimos com `net10.0` (ADR 0001) ou se deseja instalar o SDK `.NET 9`.
3. **Licença do avatar base:** `brunette-t.glb` é **CC BY-NC 4.0** (totalmente válido para TCC acadêmico não comercial). Confirmar se seguimos com ele ou se prefere trocar imediatamente para `mpfb.glb` (**CC0**, domínio público, 36,8 MB antes de otimização).
4. **Validação com a comunidade surda:** confirmar disponibilidade de pelo menos um revisor surdo usuário de LIBRAS para validar glosas/regionalismos (Etapa 4) e naturalidade do avatar (Etapa 9).
5. **Identidade Git local:** configurada temporariamente no repositório como `Gabriel <gabriel@signbridge.local>`. Informar se deseja atualizar com seu nome/e-mail real.
