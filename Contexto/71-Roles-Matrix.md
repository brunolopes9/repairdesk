# 71 - Matriz de Roles / Authz

<!-- roles-matrix-snapshot:7c4b390eb3d461b5 -->

Documento gerado para Sprint 239 e estendido em Sprint 243 (Doc 72 Fase A). A snapshot acima e a
tabela abaixo devem ser actualizadas sempre que um controller, rota, verbo HTTP ou atributo
`[Authorize]` / `[AllowAnonymous]` mudar.

## Decisão `/api/admin/*`

Não vamos mover endpoints admin-only para `/api/admin/*` nesta sprint. A decisão é manter as rotas
existentes para não quebrar frontend/API antes da beta, e reforçar a protecção com `[Authorize(Roles = "Admin")]`,
testes e esta matriz com snapshot.

## Matriz

| Controller | Endpoint | Acesso |
|---|---|---|
| AuditController | `GET /api/audit*` | `Admin` |
| BackupsController | `GET/POST /api/backups*` | `Admin` |
| AuthController | `POST /api/auth/login` (email ou username), `POST /api/auth/refresh` | `Anonymous` |
| PasswordResetController | `POST /api/auth/forgot-password`, `POST /api/auth/reset-password` | `Anonymous` + rate limit `auth-reset` |
| AuthController | `POST /api/auth/logout`, `POST /api/auth/change-password`, `GET /api/auth/me` | `Authenticated` |
| ClientesController | CRUD/export base + `GET /{id}/comunicacoes` (S453) | `Authenticated`; hard-delete `Admin` |
| ClienteTagsController (S480) | `GET /api/cliente-tags`; `GET /api/cliente-tags/segmento`; `GET /api/cliente-tags/{id}/segmento`; `PUT /api/clientes/{id}/tags` | `Authenticated` |
| ClienteTagsController (S480) | `POST/PUT/DELETE /api/cliente-tags*` (segmentos CRM do tenant) | `Admin` |
| VendaComunicacoesController (S452/S559) | `GET/POST/DELETE /api/vendas/{id}/comunicacoes` | `Authenticated` |
| DashboardController (S559) | `GET /api/dashboard` (resumo do mês, em curso, alertas, stock) | `Authenticated` |
| DevicesController (S461+S464) | `GET/POST/PUT/DELETE /api/devices*` + `GET /api/devices/by-imei/{imei}` — asset registry | `Authenticated` |
| ComprasController (S556) | `GET /api/compras*` (lista, detalhe, inventário, resumo, `faturas-recebidas/{importId}/correspondencia` S560), `POST/PUT /api/compras*`, `POST /api/compras/simulador` | `Authenticated` |
| ComprasController (S556) | `DELETE /api/compras/{id}`, `POST /api/compras/importar-excel`, `POST /api/compras/de-fatura/{importId}` (aprovar fatura lida por IA), `POST /api/compras/{id}/associar-fatura/{importId}` e `POST /api/compras/faturas-recebidas/associar-automaticamente` (S560) | `Admin` |
| VendasController (S557/S559) | `GET/POST/PUT /api/vendas*`, `POST /{id}/estado`, `PUT /{id}/fatura`, PDFs (`orcamento`, `entrada`, `entrega`, `label`, `recibo`), `GET/POST /{id}/assinaturas`, fotos `/api/vendas/{id}/fotos`, `export.csv` | `Authenticated`; `estado = Cancelada` (repõe stock) só `Admin` (verificado na action); `PUT /{id}/corrigir-precos` (S563) `Admin`; `POST /importar-fatura` (S565) `Admin`; `GET /{id}/fatura.pdf`, `GET /{id}/talao.pdf` (S569) e `GET /faturas/export` (S565) `Authenticated`; `POST /{id}/moloni/{emitir,recibo,orcamento}` e `GET /{id}/moloni/{doc}.pdf` (S567) `Authenticated`; `POST /{id}/moloni/anular` (S567) `Admin` |
| MoloniController (S567/S568) | `GET /api/moloni/estado`, `GET /documentos`, `GET /documentos/{tipo}/{id}.pdf`, `POST /documentos/Fatura/{id}/recibo`, `GET /artigos`, `GET /referencias` | `Authenticated`; `PUT`/`DELETE /api/moloni`, `POST /documentos/{tipo}/{id}/anular`, `POST`/`PUT`/`DELETE /artigos`, `POST /clientes/importar`, `POST /vendas/ligar` `Admin` |
| ApuramentoController (S573/S576/S580) | `GET /api/apuramento?ano=&trimestre=`, `PUT /pressupostos`, `POST`/`DELETE /fecho`, `GET /lembretes`, `PUT /lembretes/codigo-trading` | `Admin` |
| FornecedoresController (S579) | `POST /api/fornecedores/{id}/fundir` (juntar fornecedor repetido) | `Admin` |
| ArtigosController (S566) | `GET/POST/PUT /api/artigos*`, `GET /codigo/{codigo}`, `DELETE /{id}/lotes/{loteId}`, `POST /etiquetas.pdf`, `POST /balcao/vender`, `GET /sugestoes`, `POST /em-lote` (S569), `GET /categorias` (S570), `PUT /lotes/peca-reparacao` (S581), `POST /ligar-automatico` (18/11), `POST /balcao/previsualizar` (S582) | `Authenticated` (operacional: Admin e Empregado); `PUT /categorias` (S570), `POST /{id}/fundir`, `POST /fusoes/{fusaoId}/desfazer` (S581) `Admin` |
| PublicPortalController / PublicWarrantyController | `GET/POST /api/public/*` | `Anonymous` + rate limit `public-portal` |
| ServiceApiKeysController | `GET/POST /api/service-keys*` | `Admin` |
| UsersController | `POST /api/users/{id}/revoke-sessions`, `POST /api/users/{id}/deactivate` | `Admin` |
| **Sprint 243 (Doc 72 Fase A) — operações fiscais/credenciais/estruturais** | | |
| SupplierInvoicesController | `approve` (despesa), `reject`, `reprocess` | `Admin` |
| DespesasController | `GET /api/despesas`, `GET /resumo` (S574, totais do filtro), `GET /{id}` | `Authenticated`; `POST`, `PUT`, `DELETE`, `POST /{id}/pdf` (S586, anexar fatura) (afecta IVA dedutível) `Admin` |
| VendasController (S594) | `GET /api/vendas/pecas-encomenda` (peças em falta nas reparações em curso), `POST /api/vendas/{id}/itens/{itemId}/encomenda` (por encomendar ↔ encomendada) | `Authenticated` |
| VendasController (S595) | `GET/PUT /api/vendas/{id}/ficha` (ordem de reparação: IMEI, senha cifrada, testes, checklist), `GET /api/vendas/{id}/ordem.pdf` (2 vias) | `Authenticated` |
| PublicPortalController (S595) | `GET /api/public/repair/{slug}/ficha`, `POST /api/public/repair/{slug}/assinar` (uma vez), `GET /api/public/repair/{slug}/ordem.pdf` (via do cliente, sem senha) | `Anonymous` + rate limit `public-portal` |
| ImpressaoController (S593) | `GET /api/imprimir/vendas`, `GET /api/imprimir/compras`, `GET /api/imprimir/despesas` (lista + faturas num só PDF, com os filtros das listas) | `Authenticated` |
| TenantPreferencesController | `PUT /`, `POST /reset/{group}` | `Admin` |
| LlmUsageController | `POST/DELETE /anthropic-key` (BYOK credencial) | `Admin` |
| AutomacoesController | `POST /ingest-email/regenerate` | `Admin` |
| **Sprint 244 (Doc 72 Fase B) — configuração comercial/estrutural** | | |
| ClientesController | `DELETE /{id}` (soft-delete), `POST /import` | `Admin` |
| **Sprint 300 (Doc 80 Pillar A.1) — POS PT controlo de caixa** | | |
| **Sprint 311 (Doc 72 Fase D) — roles granulares fundação** | | |
| UsersController | `GET/PUT /{id}/roles` (gestão roles do tenant) | `Admin` |
| **Sprint 344 (Doc 83 Pillar 3) — assinaturas digitais** | | |
| **Sprint 420-422 (Doc 90) — perfil próprio, inventário, tarefas internas** | | |
| AuthController | `PUT /api/auth/me` (DisplayName + PhoneNumber próprios) | `Authenticated` |
| InternalTasksController | `GET/POST/PUT/DELETE /api/internal-tasks*` (TODO list por staff) | `Authenticated` |
| ConteudoController (S598, Doc 95) | `GET/POST/PUT/DELETE /api/conteudo*` — calendário de redes sociais, incl. `aprovar`/`rejeitar` (só aqui), `PUT /api/conteudo/{id}/tiktok` (S603, opções do TikTok escolhidas pelo dono) e pedidos de upload | `Admin` |
| ConteudoBinarioController (S598) | `GET/PUT /api/conteudo/ficheiros/{id}/binario` — proxy de ficheiros quando o storage não pré-assina (dev) | `Anonymous` + link HMAC com expiração |
| ExternalConteudoController (S598) | `GET/POST/PUT /api/external/conteudo*` — Claude cria/submete/regista publicações e lê a biblioteca; **sem aprovar** | API key scope `conteudo` |
| EmpresaAtivaController (S606) | `GET /api/auth/empresas`, `POST /api/auth/empresas/{tenantId}/ativar` — a mesma conta troca de empresa (LopesTech ↔ Cortex); só empresas próprias ou com acesso | autenticado + acesso à empresa |
| EmpresasController (S604) | `POST /api/plataforma/empresas` — o dono da plataforma (tenant LopesTech, `Plataforma:TenantDono`) cria uma empresa com admin próprio; a password é escolhida pelo link do email | `Admin` + tenant dono |
| RedesSociaisController (S599, Doc 95 Fase B) | `GET /api/redes`, `PUT /api/redes/apps`, `PUT /api/redes/auto-publicar`, `PUT /api/redes/threads/token` (S600, ligar Threads com token gerado na Meta), `GET /api/redes/{meta,threads,tiktok,youtube}/url-ligar` (S608 YouTube), `DELETE /api/redes/ligacoes/{rede}`, `GET /api/redes/tiktok/criador` (S603, conta e opções do TikTok para o ecrã de publicação) | `Admin` |
| RedesSociaisController (S599) | `GET /api/redes/{meta,threads,tiktok,youtube}/callback` — regresso do OAuth | `Anonymous` + `state` HMAC (tenant+utilizador+15 min) |
| VendasController (18/11) | `PUT /api/vendas/{id}/linhas/{itemId}/lote` — trocar a peça do stock de uma linha (o stock acerta-se; fatura igual; auditado) | `Admin` |
| PagamentosLojaController (S690) | `GET /api/loja/pagamentos`, `PUT /api/loja/pagamentos` — chaves do ifthenpay da loja (cifradas; nunca devolvidas) | `Admin` |
| PublicLojaController (S690) | `GET /api/public/loja/{slug}/ifthenpay/callback` — confirmação do pagamento pelo ifthenpay | `Anonymous` + chave anti-phishing (tempo constante) + valor = total |
| **Sprint 435-439 (Doc 91) — catálogo serviços + inbox pedidos online** | | |
| RepairRequestsController | `PUT /{id}/triagem` (notas internas + prioridade) | `Authenticated` |
| RepairRequestsController | `POST /{id}/converter-em-venda` (cria reparação em orçamento) | `Authenticated` |
| RepairRequestsController | `POST /manual` (registar lead offline) | `Authenticated` |
| **Sprint 443 (Doc 91 ponto 3) — calendar subscription** | | |
| AutomacoesController | `GET /api/automacoes/calendar-feed` (token URL) | `Authenticated` |
| AutomacoesController | `POST /api/automacoes/calendar-feed/regenerate` (rotacionar token) | `Admin` |
| PublicCalendarFeedController | `GET /api/public/calendar-feed/{token}.ics` | `AllowAnonymous` (token-auth) |

## Sprint 311 — Roles granulares (Tech / Cashier / ReadOnly)

Foram adicionadas 4 roles canónicas em `RepairDesk.Core.Auth.AppRoles`:
- `Admin` — acesso total (fiscal, RGPD, peças, fornecedores).
- `Tech` — reparações, diagnóstico, peças (não-fiscal).
- `Cashier` — vendas POS, caixa, clientes.
- `ReadOnly` — leitura apenas (dashboard, histórico).

Policies disponíveis em `RepairDesk.Core.Auth.AppPolicies`:
- `RequireAdmin` — só Admin (equivalente ao `[Authorize(Roles = "Admin")]`).
- `RequireTechOrAdmin` — Admin OU Tech.
- `RequireCashierOrAdmin` — Admin OU Cashier.
- `RequireWrite` — Admin OU Tech OU Cashier (qualquer non-readonly).

Roles são aditivas — um user pode ter `Tech + Cashier`. Os `[Authorize(Roles = "Admin")]`
existentes continuam intactos: refactor para policies fica para Fase E (controllers vão
passar a usar `[Authorize(Policy = AppPolicies.RequireXxx)]` à medida que cada feature
precisar de abrir acesso a roles não-Admin).

Para a matriz exaustiva, o teste `RolesMatrixDocTests` calcula a snapshot por reflection dos controllers.

> Out/2026 (Doc 94 Fase 2): removidos Moloni/InvoiceXpress (emissão/anulação de faturas, orçamentos, recibos, OAuth), Documentos, Avenças, Webhooks, API externa da loja, Produtos/Catálogo e relatório de IVA/Extrato.

> Nov/2026 (Sprint 615, Doc 98): `api/rotina` — qualquer utilizador autenticado; cada um só vê e regista a sua rotina pessoal (filtro por UserId no serviço).

> Nov/2026 (Sprint 616): `PUT api/vendas/{id}/fora-apuramento` — só Admin; auditado (venda sem fatura, registo interno).

> Nov/2026 (Sprint 617): `POST api/internal-tasks/{id}/foco` — qualquer staff autenticado (como o resto das tarefas).

> Nov/2026 (Sprint 619): `api/calendarios-externos` — qualquer utilizador autenticado; cada um só vê os seus calendários (endereço iCal cifrado, nunca devolvido).

> Nov/2026 (Sprint 620): `api/faturas-email` — só Admin (caixa IMAP das faturas; palavra-passe cifrada, nunca devolvida).

> Nov/2026 (Sprint 629): `POST api/conteudo/{id}/removida` (Admin) e `POST api/external/conteudo/{id}/removida` (scope conteudo) — publicação apagada nas redes.

> Nov/2026 (Sprint 646): `POST api/despesas/classificar` — só Admin (classificação em lote: só gestão / pertence a / afetação).
> Nov/2026 (Sprint 638): `POST api/conteudo/ficheiros/{id}/partes` — mesmas roles do resto de `api/conteudo` (URLs das partes de um envio por partes).
> Nov/2026 (Sprint 632): `POST api/external/email-ingest/mime` — anónimo com segredo do Email Worker (hash por empresa); `POST/DELETE api/faturas-email/cloudflare` — só Admin.

> Nov/2026 (Sprint 633): `api/financas` — só Admin (finanças do dono, inclui despesas pessoais). Em `GET api/despesas` quem não é Admin só vê o âmbito Negócio.

> Nov/2026 (Sprint 636): `POST api/loja/produtos/importar` — só Admin (rascunhos).
> Nov/2026 (Sprint 671): `PUT api/compras/{id}/linhas/{linhaId}/preco` (preço/lucro de um lote) — `Authenticated`, como o resto das compras.
> Nov/2026 (Sprint 672): `POST api/loja/produtos/gerar-texto` (texto do produto pela IA da subscrição) — só Admin.
> Nov/2026 (Sprint 674): `GET api/external/loja/aguardar` — API key com scope «loja» (o gerador do site espera aqui por mudanças).
> Nov/2026 (Sprint 656): `GET/PUT api/loja/encomendas` — só Admin. `api/public/loja/{slug}/checkout` e `.../encomendas/{ref}?t=` anónimos (IntakeSlug + rate limit + token do link); `api/public/loja/stripe/webhook` anónimo com assinatura Stripe obrigatória.
> Dez/2026: `POST api/loja/encomendas/{id}/fatura`, `GET .../fatura/previa` (22/12, pré-visualização), `.../fatura/enviar`, `POST api/loja/encomendas/emails-teste` e `GET/POST/PUT/DELETE api/loja/descontos` — só Admin. `POST api/public/loja/{slug}/desconto` anónimo (IntakeSlug + rate limit próprio «loja-desconto», 20/15 min por IP; a mesma mensagem para código inexistente ou desativado).
> Nov/2026 (Sprint 659): `api/public/loja/{slug}/conta/*` anónimos (registar, entrar, sair, eu, encomendas, recuperar, redefinir) — sessão de cliente da loja no cabeçalho X-Loja-Sessao (token aleatório, hash na BD), rate limit auth-strict/auth-reset. Sem acesso ao Mender.
> Nov/2026 (Sprint 661): `GET api/loja/newsletter` — só Admin. `api/public/loja/{slug}/newsletter` (+ `/confirmar`, `/cancelar`) anónimos: confirmação dupla por email, token de confirmação em hash, campo-armadilha anti-bot, rate limit auth-reset/auth-strict.
> Nov/2026 (Sprint 663): `PUT api/artigos/lotes/uso-interno` — mesma política do resto de `api/artigos` (abate lotes para uso da loja; auditado).

> Nov/2026 (Sprint 637): `api/external/assistente/*` — chave com scope `assistente` (age em nome de quem a criou; sem vendas/faturas/apagar; ações auditadas e desfazíveis 5 min).

> Nov/2026 (Sprint 650): `PUT api/vendas/{id}/pagamento` — qualquer staff autenticado (como entregar a venda); auditado (paga / por receber).

> Nov/2026 (Sprint 653): `api/external/assistente` — GET tarefas, POST vendas, GET faturas, POST despesas (scope «assistente», em nome do dono; desfazer 5 min: venda→cancelar, despesa→apagar).
> Nov/2026 (Sprint 679): `PUT api/vendas/{id}/adiantamento` — o cliente pagou o adiantamento do orçamento; mesmo acesso que `PUT api/vendas/{id}/pagamento` (staff), auditado.
> Nov/2026 (Sprint 682): `POST api/public/loja/{intakeSlug}/alertas-stock` — anónimo (rate limit), regista «avisa-me quando houver»; os avisos seguem quando o site lê `api/external/loja/catalogo`.
> 16/11/2026: removido `PUT api/vendas/{id}/fora-apuramento` — as vendas são todas faturadas pelo valor total.
> Nov/2026 (Sprint 687): `api/lista-encomendas` (GET/POST/PUT/DELETE, staff autenticado) e `api/external/assistente/lista-encomendas` (GET/POST, chave «assistente»).
> Nov/2026 (Sprint 688): `GET api/compras/{id}/despesas` (autenticado), `POST api/compras/{id}/passar-a-despesa` e `PUT api/despesas/{id}/compra` (Admin) — fatura mista.
> Nov/2026 (23/11): `POST api/loja/produtos/do-artigo/{artigoId}` e `POST api/loja/produtos/{id}/fotos/fornecedor` — `Admin`, como o resto da loja («Pôr na loja» automático com fotos do fornecedor e texto da IA).
> Nov/2026 (23/11): `GET api/public/loja/{slug}/pagamentos` — público (métodos do checkout: MB WAY e Multibanco no site, «link» para cartão/Apple/Google Pay).
> Nov/2026 (23/11): `GET/POST api/public/loja/{slug}/conta/provedores|social` — público (entrar com Google/Facebook); `GET/PUT api/loja/produtos/login-social` — `Admin`.
> Nov/2026 (26/11): `DELETE api/loja/visitas/sessoes/{sessao}` — só Admin («Fui eu — não contar»: apaga as visitas desse visitante).
> Dez/2026 (15/12): `GET api/loja/visitas/agora` e `GET api/loja/visitas/encomenda/{referencia}` — só Admin (quem está no site agora; percurso de quem fez a encomenda).
