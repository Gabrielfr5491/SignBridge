# ADR 0004 — Seleção e Licenciamento do Avatar 3D Base

- **Status:** Aceito (Etapa 0)
- **Data:** 2026-11-19

## Contexto

A sinalização em LIBRAS e ASL exige articulação individual dos dedos (15 ossos por mão) e expressões faciais não-manuais (52 formas Apple ARKit) além de esqueleto humanoide completo. Um modelo sem um desses requisitos inviabiliza a Via 2, a Via 3 e os diferenciais (tutor e triagem).

## Decisões

1. **Modelo base adotado para o TCC:** `brunette-t.glb` (T-pose, Ready Player Me, obtido via `met4citizen/TalkingHead`, **2,74 MiB**, **13.317 triângulos**).
   - **Auditoria no Spike B confirmada:** `67` ossos no total, **`15/15` ossos na mão esquerda**, **`15/15` ossos na mão direita**, **`52/52` blendshapes Apple ARKit** e **`15/15` visemes Oculus**, `0` erros no `gltf-validator`.
   - **Licença:** **CC BY-NC 4.0** (uso não comercial com atribuição a Ready Player Me e TalkingHead). Totalmente compatível com demonstração acadêmica / TCC.
2. **Alternativa 100% CC0 documentada:** `mpfb.glb` (gerado com Blender + MPFB, licença **CC0** — domínio público, ~36,8 MB sem otimização), utilizável caso o projeto seja futuramente comercializado após decimação de malha.
3. **Armazenamento no repositório:** arquivos `.glb` de referência externa não são versionados diretamente no Git (`.gitignore`); são baixados via script versionado (`spikes/download-assets.sh` e equivalente na app) com verificação de licença em `docs/`.

## Consequências

- Desbloqueia o rigging (Etapa 5) e o controle facial em tempo real (Etapa 8) sem necessidade de modelagem manual no Blender.
- Obrigatório incluir atribuição CC BY-NC 4.0 no `README.md` e na tela "Sobre" da aplicação.
