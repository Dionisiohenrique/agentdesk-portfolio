# AgentDesk — Evolução técnica

Direção escolhida: **aprofundar a técnica**, não alargar o escopo.
O AgentDesk já tem orquestrador, agentes, RAG, ferramentas, aprovação humana
e trace. A evolução não é adicionar mais agentes — é responder, camada por
camada, à pergunta que separa demo de produção:

> "Como você sabe que isso funciona, quanto custa, o que acontece quando
> falha no meio, e quem pode fazer o quê?"

Cada camada abaixo resolve um modo de falha real, tem critério de aceite
verificável e gera uma história boa para entrevista.

## Camada 1 — Evals: provar qualidade com números

**Problema:** hoje ninguém sabe se a triagem acerta 60% ou 98%, nem se uma
mudança de prompt melhorou ou piorou o sistema.

**Construir:**
- Dataset "golden" com 50–100 casos rotulados: mensagem → intenção esperada,
  agente esperado, documento que deve ser citado, se exige aprovação humana.
- Casos adversariais: injeção de prompt, pedido sensível disfarçado de dúvida,
  dúvida disfarçada de pedido, dado pessoal na mensagem.
- Runner que executa o dataset contra o orquestrador e reporta:
  acerto de triagem, precisão/revocação de ação sensível, citação correta,
  taxa de bloqueio indevido.
- Gate no CI: se a métrica cair abaixo do limite, o build falha.

**Pronto quando:** um relatório mostra as métricas e um PR que piora a
triagem é barrado automaticamente.

**História de entrevista:** "Não confio em prompt no olho; tenho evals com
dataset rotulado e gate no CI."

## Camada 2 — Observabilidade e custo

**Problema:** agente em produção sem métrica é caixa-preta cara.

**Construir:**
- OpenTelemetry: um span por passo do trace que já existe
  (guardrail → triagem → agente → ferramenta → aprovação).
- Métricas por agente: latência p50/p95, tokens de entrada/saída,
  custo estimado por execução, taxa de erro, taxa de aprovação/rejeição.
- Orçamento por execução: limite de tokens/chamadas; estourou, o
  orquestrador encerra com resposta segura e registra o motivo.
- Dashboard simples com custo por dia e por agente.

**Pronto quando:** dá para responder "quanto custou ontem, qual agente é o
mais caro e qual está mais lento" sem olhar log cru.

**História de entrevista:** "Controlo custo e latência por agente, com teto
por execução."

## Camada 3 — Estado durável e execução longa

**Problema:** hoje tudo vive em memória. Reiniciou, perdeu aprovações
pendentes, traces e conversas. E aprovação humana pode demorar dias.

**Construir:**
- PostgreSQL para conversas, traces, aprovações e idempotência.
- Checkpoint do fluxo: a execução pausa esperando aprovação e retoma
  exatamente de onde parou, mesmo após deploy.
- Fila (Service Bus ou RabbitMQ) + outbox para ações aprovadas:
  retry com backoff, dead-letter queue e registro de cada tentativa.
- Memória de conversa por thread, com resumo quando o histórico cresce.

**Pronto quando:** derrubar a aplicação com uma aprovação pendente, subir de
novo e aprovar — a ação executa uma única vez.

**História de entrevista:** "O fluxo é durável: pausa por dias esperando
humano e retoma sem duplicar efeito colateral."

## Camada 4 — RAG de verdade

**Problema:** a busca atual é por termos, sobre 6 documentos fixos no código.

**Construir:**
- Pipeline de ingestão: upload de documentos → chunking com overlap →
  embeddings → pgvector (ou Azure AI Search).
- Busca híbrida (vetorial + palavra-chave) com reranking dos top resultados.
- Versionamento de fonte: cada citação aponta documento + versão + trecho,
  para auditar resposta antiga mesmo após o documento mudar.
- Isolamento por cliente (tenant): um cliente nunca recupera documento de outro.
- Medir com o dataset da Camada 1: a citação certa aparece no top-2?

**Pronto quando:** adicionar um documento novo pela API e o agente passar a
citá-lo, sem deploy e sem vazar entre clientes.

**História de entrevista:** "RAG com ingestão, busca híbrida, citação
versionada e isolamento por tenant — medido por evals."

## Camada 5 — Segurança e multi-tenancy

**Problema:** ferramenta poderosa sem controle de acesso é incidente esperando.

**Construir:**
- Autenticação OAuth2; cada agente tem identidade própria e escopos
  (`tools:read`, `tools:write`, `finance:propose` — nunca `finance:execute`
  para o agente).
- Autorização por ferramenta verificada no orquestrador, não no prompt.
- Rate limit por cliente e por agente; trilha de auditoria imutável
  (append-only) de decisões e aprovações.
- Suíte adversarial contínua: os casos da Camada 1 rodando contra cada release.

**Pronto quando:** um agente comprometido por injeção de prompt não consegue
chamar ferramenta fora do escopo dele — e a tentativa fica registrada.

**História de entrevista:** "O modelo propõe; quem autoriza é código, com
identidade e escopo por agente."

## Depois das camadas: interoperabilidade

Com a base sólida, aí sim:
- **Servidor MCP em C#** expondo as ferramentas seguras (consulta e abertura
  de chamado). A ação sensível continua fora do MCP, atrás da aprovação.
- **Microsoft Agent Framework** numa branch, reimplementando o orquestrador
  e comparando: o que o framework resolve, o que ele esconde, onde o código
  próprio continua melhor.

## O que deliberadamente NÃO fazer agora

- Mais agentes especialistas (escopo sem profundidade).
- Fine-tuning (caro, e o problema atual não é o modelo).
- Kubernetes (um container resolve; complexidade sem plateia).
- Voz/avatar (demonstração bonita, zero sinal de engenharia de produção).

## Ordem de execução sugerida

| Ordem | Camada | Por quê nesta posição |
|---|---|---|
| 1 | Evals | Sem medir, toda evolução seguinte é chute |
| 2 | Observabilidade e custo | Você passa a enxergar o sistema real |
| 3 | Estado durável | Pré-requisito para aprovação que demora e para escalar |
| 4 | RAG de verdade | Maior salto de qualidade percebida pelo usuário |
| 5 | Segurança e multi-tenancy | Transforma projeto em algo vendável para empresa |
| 6 | MCP + Agent Framework | Interoperabilidade sobre base sólida |
