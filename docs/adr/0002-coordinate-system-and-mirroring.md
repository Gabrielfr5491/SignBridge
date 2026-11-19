# ADR 0002 — Sistema de Coordenadas, Conversão MediaPipe → glTF e Espelhamento

- **Status:** Aceito (Etapa 0)
- **Data:** 2026-11-19

## Contexto

O pipeline 3D recebe landmarks do navegador (MediaPipe `HolisticLandmarker`) e os transforma em vetores normalizados, ângulos de articulação e keyframes de rotação em arquivos `.glb` (glTF 2.0) renderizados no Three.js. Confundir sistemas de coordenadas (mão esquerda vs mão direita, imagem 2D vs metros 3D, espelho selfie) causa inversão de braços, mãos torcidas ou lateralidade incorreta em verbos direcionais.

## Decisões

1. **Separação estrita entre 2D e 3D:**
   - **Geometria 3D, cinemática, normalizador, Filtro 1€, verbos direcionais e tutor:** usam exclusivamente **`worldLandmarks`** (`poseWorldLandmarks`, `leftHandWorldWorldLandmarks`, `rightHandWorldWorldmarks`), expressos em **metros**, centrados na origem anatômica do modelo MediaPipe.
   - **Overlay 2D em `<canvas>`:** usa exclusivamente landmarks normalizados de imagem (`[0, 1]` em X/Y).

2. **Normalização Anatômica (Invariante a escala e translação):**
   - Centro dos ombros (índices Pose `11` esquerdo e `12` direito):
     $$O = \frac{P_{\text{ombro\_esq}} + P_{\text{ombro\_dir}}}{2}$$
   - Distância biacromial:
     $$D = \|P_{\text{ombro\_esq}} - P_{\text{ombro\_dir}}\|_2$$
     (com guarda contra divisão por zero quando $D < \epsilon = 10^{-4}\text{ m}$).
   - Ponto normalizado:
     $$P_{\text{norm}} = \frac{P - O}{D}$$

3. **Conversão MediaPipe World → glTF 2.0 / Three.js:**
   - MediaPipe `worldLandmarks` usa eixo `+X` para a esquerda anatômica/direita da imagem não espelhada (conforme lado da câmera), `+Y` para **baixo**, e `+Z` afastando-se da câmera (profundidade).
   - glTF 2.0 e Three.js usam sistema **destro (right-handed)** com **`+Y` para cima** e **`+Z` para frente** do personagem.
   - A transformação aplicada é a matriz diagonal:
     $$M_{\text{mp}\to\text{gltf}} = \begin{pmatrix} 1 & 0 & 0 \\ 0 & -1 & 0 \\ 0 & 0 & -1 \end{pmatrix}, \quad \det(M) = +1$$
     Isto equivale a $P_{\text{gltf}} = (x, -y, -z)$: uma **rotação pura de 180° em torno do eixo X**, que preserva a quiralidade (determinante $+1$, sem reflexão espúria de mão esquerda/direita).

4. **Espelhamento Selfie e Modo Canhoto como Flags Separadas:**
   - O espelhamento visual de câmera selfie (`isMirrored`) **nunca é embutido** na matriz $M_{\text{mp}\to\text{gltf}}$.
   - Quando a imagem da webcam está espelhada horizontalmente apenas na exibição CSS (`scaleX(-1)`), os `worldLandmarks` vêm do frame não-espelhado enviado ao Worker, preservando a lateralidade anatômica real.
   - Mãos esquerda e direita são sempre identificadas pelo **rótulo de lateralidade** (`Left` / `Right`), e o modo canhoto do tutor é tratado por espelhamento explícito de alvo no avaliador.

5. **Validação por Verdade em Campo na Etapa 3 (TDD):**
   - A conversão será travada por testes unitários com poses sintéticas conhecidas antes de ligar ao avatar:
     - Braço estendido para cima no mundo real → $+Y_{\text{gltf}} > 0$.
     - Mão apontando na direção da câmera (para frente do sinalizador) → $+Z_{\text{gltf}} > 0$.
     - Separação ombro direito/esquerdo consistente com avatar voltado para `+Z`.

## Consequências

- Elimina inversões silenciosas de eixos entre Python/MediaPipe, C# (`System.Numerics` / `SharpGLTF`) e Three.js.
- Qualquer ajuste futuro descoberto no teste em campo altera um único conversor testado em `SignBridge.Core`.
