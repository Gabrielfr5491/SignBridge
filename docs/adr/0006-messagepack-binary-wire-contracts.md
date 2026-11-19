# ADR 0006 — Contratos Binários Imutáveis em MessagePack

- **Status:** Aceito (Etapa 1)
- **Data:** 2026-11-19

## Contexto

O transporte em tempo real (30 FPS) entre o frontend Angular (`@microsoft/signalr-protocol-msgpack`) e o backend ASP.NET Core (`Microsoft.AspNetCore.SignalR.Protocols.MessagePack`) trafega quadros holísticos (`HolisticFramePayload`), resultados de tradução (`UnifiedTranslationResult`), pacotes pivô entre línguas de sinais (`SignToSignPacketDto`) e comandos de reprodução do avatar 3D (`TargetAvatarCommandDto`).

Em `MessagePack-CSharp`, chaves inteiras (`[Key(0)]`) serializam objetos como arrays posicionais na camada JavaScript/TypeScript, enquanto chaves textuais (`[Key("camelCase")]`) serializam como mapas nomeados compatíveis diretamente com interfaces TypeScript no cliente SignalR JS/TS.

## Decisões

1. **Imutabilidade estrita:** todos os quatro contratos em `SignBridge.Core.Contracts` são `sealed record` com propriedades `init`-only (`required` onde obrigatório), sem setters mutáveis.
2. **Chaves string `camelCase` (`[Key("...")]`):** garantem interoperabilidade direta e legível com o cliente `@microsoft/signalr-protocol-msgpack` no Angular, sem acoplamento posicional de arrays entre C# e TypeScript.
3. **Arrays planos de coordenadas e blendshapes (`IReadOnlyList<float>`):** vetores 3D de landmarks (`poseWorldLandmarks`, `leftHandWorldLandmarks`, `rightHandWorldLandmarks`) e os `52` coeficientes ARKit (`faceBlendshapes`) trafegam como sequências contíguas de `float` (x, y, z sequenciais) para minimizar overhead de objetos por landmark a 30 FPS.
4. **Valor padrão de transição de clipe:** `TargetAvatarCommandDto.CrossFadeSeconds` possui valor padrão explícito `0.22f`, alinhado ao requisito de `crossFadeTo(0.22)` no Three.js.

## Consequências

- Qualquer alteração de campo nos contratos quebra imediatamente os testes de round-trip em `BinaryContractsSerializationTests`.
- Os contratos são compartilhados sem puxar dependências de infraestrutura para `SignBridge.Core` (apenas `MessagePack.Annotations`).
