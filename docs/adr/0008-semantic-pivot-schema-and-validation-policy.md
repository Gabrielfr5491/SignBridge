# ADR 0008 — Esquema PostgreSQL do Pivô Semântico, Cache em Memória e Política Linguística

- **Status:** Aceito (Etapa 4)
- **Data:** 2026-11-19

## Contexto

O Pivô Semântico sustenta as três vias de tradução do SignBridge 3D (`LIBRAS`, `ASL`, `PT-BR` e `EN-US`), regionalismos por UF (`LIBRAS-BR`, `LIBRAS-BA`, `LIBRAS-SP`) e datilologia (`A–Z`). O banco escolhido no ADR 0003 é **PostgreSQL** via **Entity Framework Core**, enquanto o loop de tradução em tempo real (Etapa 8) precisa responder em microssegundos sem abrir I/O de banco a cada quadro de 30 FPS.

## Decisões

1. **Separação Clean Architecture entre Domínio (`SignBridge.Core`) e Persistência (`SignBridge.Api`):**
   - `SignBridge.Core/Pivot/` mantém entidades puras (`ConceptNode`, `SignVariant`, `FingerspellingMap`, `FalseCognateEntry`), o catálogo seed fechado (`MvpSemanticSeedCatalog`, 40 conceitos do Spike D), a abstração `ISemanticPivotRepository`, `InMemorySemanticPivotRepository`, `CachedSemanticPivotRepository` e `CrossSignTranslationService` sem depender de EF Core ou Npgsql.
   - `SignBridge.Api/Persistence/` abriga `SignBridgeDbContext`, `DesignTimeSignBridgeDbContextFactory`, `PostgresSemanticPivotRepository` e migrations versionadas (`InitialSemanticPivot`).

2. **Alinhamento de Pacotes EF Core (`10.0.15` + `Npgsql 10.0.3`):**
   - `Npgsql.EntityFrameworkCore.PostgreSQL@10.0.3` traz `EF Core 10.0.4`, enquanto `Microsoft.EntityFrameworkCore.Design@10.0.1` carrega dependência transitiva vulnerável (`NU1902/NU1903`). Fixamos explicitamente `Microsoft.EntityFrameworkCore.Design@10.0.15` (`PrivateAssets="all"`) junto a `Microsoft.EntityFrameworkCore.Relational@10.0.15` em `SignBridge.Api.csproj`, mantendo uma única versão sem avisos em toda a solution.
   - Regras de estilo (`IDE0161`, `CA1861`) são suprimidas no `.editorconfig` exclusivamente para `[src/SignBridge.Api/Persistence/Migrations/*.cs]` (código autogerado pelo `dotnet ef`).

3. **Modelagem Relacional PostgreSQL:**
   - Tabelas em `snake_case`: `concept_nodes` (PK natural `concept_id`), `sign_variants`, `fingerspelling_maps` e `false_cognates` (PK `bigint generated always as identity`).
   - Tipos sem limites artificiais (`text`), `timestamptz`, índice explícito na FK `sign_variants.concept_id` (`ix_sign_variants_concept_id`), índices únicos compostos (`ux_sign_variants_concept_locale`, `ux_fingerspelling_maps_direction_letter`, `ux_false_cognates_direction_symbol`) e constraints `CHECK` garantindo `validation_status IN ('PENDENTE_VALIDACAO', 'VALIDADO')`.

4. **Cache de Caminho Quente em Memória (`FrozenDictionary`):**
   - `CachedSemanticPivotRepository` decora o repositório subjacente (PostgreSQL quando `SignBridgeDb` está configurado ou `InMemorySemanticPivotRepository` caso contrário), materializando um snapshot imutável em `FrozenDictionary` na primeira leitura e invalidando-o automaticamente após mutações (`UpsertVariantAsync` / `AddFalseCognateAsync`).

5. **Política de Rigor Linguístico e Passagem Direta (Princípio #4):**
   - **Zero invenção de memória:** todas as `86` variantes lexicais (`40 LIBRAS-BR`, `40 ASL-US`, `3 LIBRAS-BA`, `3 LIBRAS-SP`) e `52` entradas de datilologia (`A–Z`, ida e volta) entram com `PENDENTE_VALIDACAO`, registradas para auditoria em [`docs/PENDENTE_VALIDACAO.md`](../PENDENTE_VALIDACAO.md).
   - **`false_cognates` semeada vazia (`0` linhas):** letras citadas de memória no prompt original (`T, F, G, H, P, Q`) não entram sem fonte bibliográfica + aprovação de revisor surdo; `FalseCognateEntry.Validate()` bloqueia qualquer inserção sem `SourceReference`.
   - **`CrossSignTranslationService`:** preserva `DirectionalVector` e os 52 `FaceBlendshapes` intactos e roteia nomes próprios (removendo diacríticos para `A–Z`) e termos fora do vocabulário para a datilologia.

## Consequências

- A troca entre armazenamento em memória (testes/CI sem banco) e PostgreSQL (local/Supabase) é transparente via string de conexão.
- Itens ainda marcados como `PENDENTE_VALIDACAO` ficam explicitamente visíveis antes da demonstração final na banca.
