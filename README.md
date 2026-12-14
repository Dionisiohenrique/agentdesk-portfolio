![Dashboard](/docs/dashboard.png)

# AgentDesk — Orquestrador de Agentes de IA em .NET


**[▶ Demo ao vivo](https://agentdesk-7dpz.onrender.com/)** · [Código no GitHub](https://github.com/Dionisiohenrique/agentdesk-portfolio)

> A demo roda no plano gratuito e dorme após 15 min sem uso — o primeiro acesso pode levar ~1 min para acordar. Dados fictícios, modelo mock determinístico.

Central de atendimento inteligente em que um **orquestrador (supervisor)** recebe a
mensagem do cliente, aplica proteções, classifica a intenção e delega para
**agentes especialistas** — conhecimento (RAG), suporte, financeiro e comercial.
Ações sensíveis (reembolso, cancelamento, desconto) **nunca executam direto**:
viram um pedido de aprovação humana, e tudo fica registrado numa trilha de auditoria.

> A ideia do projeto: mostrar a diferença entre "um chatbot que chama um LLM" e
> um sistema de agentes que uma empresa colocaria em produção.

## O que ele demonstra

- **Orquestração multiagente** — triagem, roteamento por intenção e agentes com
  responsabilidades e ferramentas próprias.
- **RAG com citação de fontes** — o agente de conhecimento responde a partir da
  base e mostra de qual documento veio a resposta; sem fonte, ele admite que não sabe.
- **Tool calling com escopo** — cada agente só enxerga as ferramentas dele;
  o modelo nunca chama a ferramenta diretamente.
- **Human-in-the-loop** — ação sensível é proposta pelo agente e só executa
  depois de um humano aprovar, uma única vez.
- **Guardrails** — mascaramento de dados pessoais (e-mail, CPF, telefone) e
  bloqueio básico de injeção de prompt antes de qualquer ferramenta rodar.
- **Observabilidade** — cada execução gera um trace com ator, ação, detalhe e
  tempo de cada passo.
- **Idempotência** — repetir o pedido com a mesma chave devolve o resultado
  original sem executar nada de novo.
- **Modelo plugável** — roda sem chave de API (mock determinístico) ou com
  qualquer provedor compatível com o formato OpenAI, só por variável de ambiente.

## Arquitetura

```mermaid
flowchart TD
    C[Cliente / Dashboard] -->|POST /api/chat| O[Orquestrador]
    O --> G[Guardrails<br/>PII + injeção de prompt]
    G --> T[Triagem<br/>classifica a intenção]
    T --> K[Agente de Conhecimento<br/>RAG + citações]
    T --> S[Agente de Suporte<br/>pedido / chamado]
    T --> F[Agente Financeiro<br/>boleto / ações sensíveis]
    T --> V[Agente Comercial<br/>planos e preços]
    K --> KB[(Base de conhecimento)]
    S --> TOOLS[Ferramentas de negócio]
    F --> TOOLS
    F -->|ação sensível| H[Fila de aprovação humana]
    H -->|aprovado| TOOLS
    O --> TR[(Trace / auditoria)]
```

```
src/
  AgentDesk.Core/    Regras do sistema, sem dependência de web nem de pacotes
    Orchestrator.cs    Supervisor: guardrails, triagem, HITL, trace, idempotência
    Agents.cs          Os quatro agentes especialistas
    KnowledgeAndTools.cs  Base de conhecimento (RAG) e ferramentas de negócio
    Guardrails.cs      Mascaramento de PII e detecção de injeção de prompt
    ChatModel.cs       Abstração do LLM: mock + cliente OpenAI-compatível
    Domain.cs          Contratos (request, trace, aprovação, resultado)
  AgentDesk.Api/     ASP.NET Core Minimal API + dashboard em wwwroot
tests/
  AgentDesk.SelfTests/  Testes de comportamento executáveis, sem framework externo
```

## Como rodar

Pré-requisito: .NET 8 SDK ou superior. Nenhum pacote externo, nenhuma chave.

```bash
dotnet run --project src/AgentDesk.Api
```

Abra o endereço exibido no terminal (ex.: http://localhost:5000) e use os
botões de exemplo: peça um reembolso e veja a ação cair na fila de aprovação
em vez de executar; aprove e veja a execução registrada.

Testes:

```bash
dotnet run --project tests/AgentDesk.SelfTests
```

Docker:

```bash
docker build -t agentdesk .
docker run -p 8080:8080 agentdesk
```

### Usando um LLM de verdade

```bash
export LLM_BASE_URL=https://api.openai.com/v1
export LLM_API_KEY=sua-chave
export LLM_MODEL=gpt-4o-mini
dotnet run --project src/AgentDesk.Api
```

A chave fica só no ambiente — nunca no repositório (o `.gitignore` já bloqueia `.env`).

### Exemplos de API

```bash
curl -X POST http://localhost:5000/api/chat \
  -H "Content-Type: application/json" \
  -d '{"message":"Quero reembolso da minha compra","customerId":"cliente-1"}'

curl http://localhost:5000/api/approvals
curl -X POST http://localhost:5000/api/approvals/{id}/approve
curl http://localhost:5000/api/agents
```

## Decisões de projeto (o que defender numa entrevista)

1. **O orquestrador é código determinístico, não um prompt.** Triagem, guardrails
   e aprovação são regras testáveis. O LLM entra onde ele é bom: interpretar e
   redigir. Isso torna o comportamento auditável e previsível.
2. **Agente propõe, humano dispõe.** Qualquer ação com impacto financeiro ou
   irreversível passa por aprovação. O agente financeiro nem tem acesso ao
   método que executa o reembolso — quem chama é o fluxo de aprovação.
3. **Resposta sem fonte não é resposta.** O RAG cita documento e relevância;
   se nada é encontrado, o agente diz que não sabe em vez de inventar.
4. **Trace desde o primeiro dia.** Sem registrar ator, ação e tempo de cada
   passo, não há como depurar agente em produção nem auditar decisão automatizada.
5. **Sem dependência desnecessária.** A demo roda com `dotnet run` puro.
   Frameworks entram quando resolvem um problema real — ver roadmap.

## Roadmap de evolução

A direção escolhida é **aprofundar a técnica** em camadas — evals,
observabilidade e custo, estado durável, RAG real, segurança e
multi-tenancy — detalhadas em [`docs/EVOLUCAO-TECNICA.md`](docs/EVOLUCAO-TECNICA.md),
com critério de aceite e ordem de execução.

- [ ] Trocar a busca por termos por **embeddings + pgvector** (ou Azure AI Search),
      mantendo o contrato de citação.
- [ ] Reimplementar o orquestrador com **Microsoft Agent Framework**
      (sucessor de Semantic Kernel + AutoGen) e comparar os dois desenhos.
- [ ] Expor as ferramentas como **servidor MCP** em C#, para qualquer cliente
      de IA consumi-las com o mesmo controle de escopo.
- [ ] Classificação de intenção com modelo pequeno e **saída estruturada**,
      com conjunto de avaliação (evals) medindo acerto da triagem.
- [ ] Persistir traces e aprovações em PostgreSQL; fila (Service Bus/Kafka)
      para execuções longas.
- [ ] Autenticação OAuth2 com escopo por ferramenta e identidade por agente.
- [ ] Observabilidade com OpenTelemetry / LangSmith: custo, latência e
      taxa de aprovação por agente.
- [ ] Migrar os self-tests para xUnit e adicionar CI no GitHub Actions.

## Como apresentar este projeto

**Pitch de 30 segundos:** "Construí um orquestrador de agentes em .NET: ele
classifica a intenção do cliente, delega para agentes especialistas com
ferramentas próprias, responde com RAG citando fontes e segura ações
financeiras até um humano aprovar — tudo com trilha de auditoria e testes."

**Bullets para currículo/LinkedIn:**

- Desenvolvi sistema multiagente em C#/.NET com orquestrador supervisor,
  roteamento por intenção e agentes especialistas (suporte, financeiro, comercial).
- Implementei RAG com citação de fontes, guardrails contra injeção de prompt
  e mascaramento de dados pessoais.
- Criei fluxo human-in-the-loop para ações sensíveis, com idempotência e
  trilha de auditoria completa por execução.

**Perguntas prováveis e onde estudar a resposta no código:**

| Pergunta | Arquivo |
|---|---|
| Como você evita que o agente execute algo perigoso? | `Orchestrator.cs`, `Agents.cs` (FinanceAgent) |
| Como funciona o RAG e como evoluiria? | `KnowledgeAndTools.cs` |
| E se o usuário tentar manipular o prompt? | `Guardrails.cs` |
| Como troca o provedor de LLM? | `ChatModel.cs` |
| Como depura uma decisão errada do agente? | trace em `Domain.cs` / `Orchestrator.cs` |
| Como garante que não executa duas vezes? | idempotência em `Orchestrator.cs` |

---

Projeto de portfólio — dados, clientes e documentos são fictícios.

## Licença

MIT — veja o arquivo [`LICENSE`](LICENSE).
