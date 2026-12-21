using RepairDesk.Core.Enums;

namespace RepairDesk.Core.Entities;

public class Tenant : BaseEntity
{
    public required string Name { get; set; }
    public string? LegalName { get; set; }
    public string? Nif { get; set; }
    public string? Address { get; set; }
    public string? PostalCode { get; set; }
    public string? Locality { get; set; }
    public string? Country { get; set; } = "PT";
    public string? Phone { get; set; }
    public string? Email { get; set; }
    /// <summary>21/12 (Bruno): para onde vão os pedidos de contacto do site (ex.: contacto@lopestech.pt), para responder
    /// ao cliente desse endereço. Vazio = <see cref="Email"/>.</summary>
    public string? EmailPedidos { get; set; }
    public string? Website { get; set; }
    public string? Iban { get; set; }
    public string? CaePrincipal { get; set; }
    public string? CaeSecundarios { get; set; } // CSV de códigos: "47401,58290,95101,95102"
    public RegimeFiscal RegimeFiscal { get; set; } = RegimeFiscal.IsentoArt53;
    public string? TermosCondicoes { get; set; }
    public string? LogoUrl { get; set; }
    public string? PrimaryColor { get; set; }
    public bool IsActive { get; set; } = true;
    public bool OnboardingCompletado { get; set; }

    // Garantia (defaults aplicados quando uma reparação é entregue)
    public int GarantiaDiasDefault { get; set; } = 90;
    public string? GarantiaCoberturaDefault { get; set; }
    public string? GarantiaExclusoesDefault { get; set; }

    // Garantia em Vendas — DL 84/2021 obriga 3 anos para consumo (1095 dias).
    // Refurbished pode ser reduzido até 18 meses (540 dias) só com acordo expresso.
    // Sprint 127: granularidade por CondicaoArtigo. Default flat (Novo) + 3 condições
    // adicionais. Tenant pode subir todas para 1095 se quiser política comercial uniforme
    // (ex: LopesTech dá 3 anos a refurbished como estilo iServices, acordo em /termos).
    public int GarantiaVendaDiasDefault { get; set; } = 1095;
    public int GarantiaVendaOpenBoxDias { get; set; } = 730;          // 2 anos — entre novo e refurbished
    public int GarantiaVendaRecondicionadoDias { get; set; } = 540;   // 18m mínimo legal DL 84/2021
    public int GarantiaVendaUsadoDias { get; set; } = 540;            // 18m mínimo legal
    public string? GarantiaVendaCoberturaDefault { get; set; }
    public string? GarantiaVendaExclusoesDefault { get; set; }

    // Google Reviews funil (mostrado ao cliente quando avalia 4-5 estrelas)
    public string? GoogleReviewUrl { get; set; }


    // Sprint 167b: plano SaaS + quota LLM mensal.
    // Free=100 chamadas/mês, Pro=1000, Enterprise=ilimitado (usa key própria).
    // Tenant sem plano definido → Free por defeito (gracefully).
    public TenantPlan Plan { get; set; } = TenantPlan.Free;
    /// <summary>Quota override per-tenant. NULL → usa default do plano (100/1000/ilimitado).</summary>
    public int? LlmQuotaMonthly { get; set; }

    // Sprint 172: Anthropic API key BYOK opcional. NULL = usa central key Bruno.
    // Preenchido = tenant paga Anthropic directo (zero quota RepairDesk).
    public string? AnthropicApiKeyCipherText { get; set; }
    public DateTime? AnthropicValidatedAt { get; set; }

    // Sprint 567: Moloni ON — os documentos fiscais (faturas, recibos, orçamentos) emitem-se lá pela API.
    public string? MoloniApiKeyCipherText { get; set; }
    public int? MoloniCompanyId { get; set; }
    /// <summary>Séries por tipo de venda, ids de artigos genéricos e métodos de pagamento (JSON, ver MoloniConfig).</summary>
    public string? MoloniConfigJson { get; set; }

    // Sprint 599 (Doc 95 Fase B): app Meta (Facebook+Instagram) e app Threads do tenant — o dono
    // escreve-as em Definições → Redes sociais; o secret fica cifrado (como o BYOK Anthropic).
    public string? MetaAppId { get; set; }
    /// <summary>23/11: «Continuar com Google» na loja — Client ID (público) da app OAuth do Google.</summary>
    public string? LojaGoogleClientId { get; set; }
    /// <summary>23/11: «Continuar com Facebook» na loja — App ID (público) da app de consumidor «LopesTech Loja».
    /// A app das Redes sociais é do tipo Empresa e não faz login de clientes.</summary>
    public string? LojaFacebookAppId { get; set; }
    public string? MetaAppSecretCipherText { get; set; }
    /// <summary>Configuração do «Facebook Login for Business» (config_id) — define as permissões pedidas no login.</summary>
    public string? MetaLoginConfigId { get; set; }
    public string? ThreadsAppId { get; set; }
    public string? ThreadsAppSecretCipherText { get; set; }
    /// <summary>
    /// O servidor publica sozinho o conteúdo aprovado. Desligado por defeito: enquanto o Claude agenda
    /// à mão nas redes, ligar isto faria publicações duplicadas.
    /// </summary>
    public bool ConteudoAutoPublicar { get; set; }

    // Sprint 601 (Doc 95 Fase B2): app TikTok (Content Posting API). Secret cifrado.
    public string? TikTokClientKey { get; set; }
    public string? TikTokClientSecretCipherText { get; set; }
    /// <summary>Privacidade escolhida pelo dono para os vídeos (PUBLIC_TO_EVERYONE, MUTUAL_FOLLOW_FRIENDS, FOLLOWER_OF_CREATOR, SELF_ONLY).</summary>
    public string? TikTokPrivacidade { get; set; }

    // Sprint 690: pagamentos da loja online pelo ifthenpay (Pay by Link). Ambas cifradas; o dono cola-as em Definições.
    public string? IfthenpayGatewayKeyCipherText { get; set; }
    public string? IfthenpayAntiPhishingKeyCipherText { get; set; }
    /// <summary>
    /// Sprint 700: chaves de cada método («MB|XXX-000000;MBWAY|…;CCARD|…;GOOGLE|…;APPLE|…»), cifradas.
    /// Uma Gateway Key «dinâmica» não tem métodos associados no ifthenpay — sem isto a página de pagamento abre vazia.
    /// </summary>
    public string? IfthenpayContasCipherText { get; set; }

    // Sprint 608 (Doc 95 Fase B3): cliente OAuth do Google (YouTube Data API v3). Secret cifrado.
    public string? YouTubeClientId { get; set; }
    public string? YouTubeClientSecretCipherText { get; set; }

    /// <summary>
    /// Sprint 575: data de início de atividade nas Finanças — conta para as estimativas (redução dos coeficientes
    /// de IRS nos 2 primeiros anos; isenção de Segurança Social nos primeiros 12 meses). Null = data da 1.ª venda.
    /// </summary>
    public DateTime? InicioAtividade { get; set; }

    /// <summary>Sprint 622 (Doc 98 F6): sujeito passivo misto — percentagem de dedução provisória (ex.: 20) e desde quando vale.</summary>
    public decimal? ProRataPercent { get; set; }

    /// <summary>
    /// Sprint 624 (Doc 98 §4.1): o trading esteve num código da tabela do art. 151.º (CIRS 1519, coeficiente 0,75) até
    /// esta data; as faturas depois dela vão a 0,35 (ex.: 66190 desde 09/11/2026). Null = usa só TradingNaTabela151.
    /// </summary>
    public DateTime? TradingTabela151Ate { get; set; }

    /// <summary>Sprint 633 (Doc 99): objetivo de saldo mensal do dono (o Excel usava 1 500 €).</summary>
    public decimal? ObjetivoMensal { get; set; }
    public DateTime? ProRataInicio { get; set; }

    /// <summary>Sprint 576: contribuição mensal à Segurança Social que paga hoje (para comparar com a estimativa).</summary>
    public decimal? SsContribuicaoAtual { get; set; }

    /// <summary>
    /// Sprint 580: ano do IRS Jovem (art. 12.º-B CIRS) em que o titular está no ano das estimativas — 1.º = 100% isento,
    /// 2.º–4.º = 75%, 5.º–7.º = 50%, 8.º–10.º = 25%. Null = não tem IRS Jovem.
    /// </summary>
    public int? IrsJovemAno { get; set; }

    /// <summary>Sprint 580: deduções à coleta previstas (o total que o e-fatura mostra: gerais familiares, saúde…).</summary>
    public decimal? DeducoesColeta { get; set; }

    /// <summary>
    /// Sprint 580: a informática e as reparações estão num código da tabela do art. 151.º (coeficiente 0,75)? Por
    /// defeito não — os CAE 62100/95101/95102 não estão na tabela (0,35).
    /// </summary>
    public bool ServicosNaTabela151 { get; set; }

    /// <summary>Sprint 580: o trading está num código da tabela do art. 151.º (ex.: CIRS 1519 → 0,75)? Por defeito sim (prudente).</summary>
    public bool TradingNaTabela151 { get; set; } = true;

    /// <summary>
    /// Sprint 580: quando o dono confirmou que reviu o código de atividade do trading (tirar do 1519 → 0,35).
    /// Null = lembrete ainda ativo.
    /// </summary>
    public DateTime? CodigoTradingRevistoEm { get; set; }

    // Sprint 173: email forwarding ingest per-tenant (RGPD-clean).
    public string? IngestEmailSlug { get; set; }

    // Sprint 620 (Doc 98 F5): caixa dedicada às faturas (IMAP) — o Mender lê de 5 em 5 min. Palavra-passe cifrada.
    public string? FaturasImapHost { get; set; }
    public int? FaturasImapPort { get; set; }
    public string? FaturasImapUser { get; set; }
    public string? FaturasImapPasswordCifrada { get; set; }
    public DateTime? FaturasImapUltimaLeitura { get; set; }
    public string? FaturasImapUltimoErro { get; set; }

    // Sprint 632 (Doc 98 F5): endereço de receção na Cloudflare (ex.: faturas@lopestech.pt). O Email Worker envia o
    // email inteiro (MIME) para o Mender com um segredo; aqui só fica o hash (SHA-256) do segredo.
    public string? FaturasEmailEndereco { get; set; }
    public string? FaturasEmailSegredoHash { get; set; }
    public DateTime? FaturasEmailUltimoEm { get; set; }

    // Sprint 354 (Doc 83 Pillar 9): slug público para widget de repair-request no website.
    // NULL = widget desactivado. Gerado on-demand em Definições.
    public string? IntakeSlug { get; set; }

    /// <summary>
    /// Sprint 443 (Doc 91 follow-up): token público para subscrição .ics em
    /// Google Calendar / Apple Calendar / Outlook. NULL = feed não emitido.
    /// Gerado on-demand em /agendamentos. Pode ser rotated para invalidar acesso.
    /// </summary>
    public string? CalendarFeedToken { get; set; }

    // Sprint 175: retention policy por tipo de SupplierInvoiceImport.
    // Defaults conservadores PT (CIRS art. 123 obriga arquivo fiscal 10 anos).
    // Cron diário às 3h apaga PDFs raw + soft-delete entity quando expira.
    // Metadata estruturada (items JSON, totais, IVA) mantém-se sempre — é o
    // "accounting vault" do tenant.
    /// <summary>Dias após criação para apagar imports Rejected. NULL = nunca.</summary>
    public int? RetentionRejectedDays { get; set; } = 15;
    /// <summary>Dias após criação para apagar imports Failed (parsing falhou). NULL = nunca.</summary>
    public int? RetentionFailedDays { get; set; } = 30;
    /// <summary>Dias após aprovação para apagar PDF raw (metadata fica). NULL = permanente (recomendado para PT).</summary>
    public int? RetentionApprovedPdfDays { get; set; } = null;
}

public enum TenantPlan
{
    Free = 0,
    Pro = 1,
    Enterprise = 2,
}
