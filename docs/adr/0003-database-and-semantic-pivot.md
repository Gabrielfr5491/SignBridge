# ADR 0003 — Banco de Dados Único e Cache do Pivô Semântico

- **Status:** Aceito (Etapa 0)
- **Data:** 2026-11-19

## Contexto

O Pivô Semântico mapeia conceitos universais (`ConceptId`) para variantes regionais (`LIBRAS-BR`, `LIBRAS-BA`, `LIBRAS-SP`, `ASL-US`), glosas, referências bibliográficas, status de validação (`PENDENTE_VALIDACAO` / `VALIDADO`), mapeamentos de datilologia (`FingerspellingMap`), falsos cognatos e metadados de consentimento/amostras do estúdio `/training`. O prompt original mencionava Neo4j e PostgreSQL como alternativas.

## Decisões

1. **Banco único: PostgreSQL** acessado via **Entity Framework Core + `Npgsql.EntityFrameworkCore.PostgreSQL` (`10.0.3`)** (localmente via container/serviço Postgres e em produção hospedada no Supabase).
2. **Neo4j rejeitado:** o modelo de dados do pivô é estritamente relacional (entidades `ConceptNode`, `SignVariant`, `FingerspellingMap`, `FalseCognate`, `TrainingSampleConsent`) com consultas de profundidade 1 por `ConceptId` ou `(Language, Region, Gloss)`. Um segundo banco adicionaria complexidade operacional, custo de RAM em deploy gratuito e latência de sincronização sem benefício de travessia de grafo profundo.
3. **Caminho quente em memória (`30 FPS`):** o repositório do pivô semântico mantém cache em memória (`IMemoryCache` / dicionário imutável atualizado na escrita pelo `/training`), garantindo consultas de tradução LIBRAS ↔ ASL em microssegundos sem I/O de banco durante o loop de 30 FPS da sala SignalR.

## Consequências

- Stack de persistência unificada, migrações versionadas pelo EF Core e compatibilidade direta com plano gratuito do Supabase na Etapa 10.
