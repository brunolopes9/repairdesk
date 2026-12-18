using System.Collections.Concurrent;

namespace RepairDesk.Services.Loja;

/// <summary>Quem está no site neste momento (Mender → Loja online → Visitas → «Agora no site»).</summary>
public sealed record PresencaDto(string Sessao, string Visitante, string? Cliente, string? Caminho, string? Titulo,
    DateTime PaginaDesde, DateTime Inicio, DateTime UltimoSinal, int Paginas, string? Dispositivo, string? Sistema, string? Origem,
    bool Carrinho, bool Checkout, bool Pagamento, bool Comprou, decimal? Valor, string? Encomenda, bool Ativo);

/// <summary>
/// 15/12 (Bruno: «devia saber onde ela anda, em que página, a fazer o quê, há quanto tempo»): estado AO VIVO de cada
/// visita, só em memória (singleton). O site manda um sinal «ativo» a cada 20 s enquanto o separador está visível —
/// esses sinais não vão para a base de dados (só alimentam isto). Uma visita sem sinal há 90 s deixa de estar «no
/// site»; ao fim de 15 min sai da memória. Um único servidor: se um dia houver vários, isto passa para o Redis.
/// </summary>
public sealed class PresencaSite
{
    public static readonly TimeSpan Ativo = TimeSpan.FromSeconds(90);
    public static readonly TimeSpan Esquecer = TimeSpan.FromMinutes(15);
    private const int Max = 2_000;

    private sealed class Estado
    {
        public required Guid TenantId;
        public required string Sessao;
        public required string Visitante;
        public string? Cliente, Caminho, Titulo, Dispositivo, Sistema, Origem, Encomenda;
        public DateTime Inicio, PaginaDesde, UltimoSinal;
        public int Paginas;
        public bool Carrinho, Checkout, Pagamento, Comprou, Escondido, AvisoCheckout;
        public decimal? Valor;
    }

    private readonly ConcurrentDictionary<string, Estado> _visitas = new(StringComparer.Ordinal);

    /// <summary>Atualiza a visita com um evento. Devolve true só na 1.ª vez que esta visita abre o checkout (para avisar o dono uma vez).</summary>
    public bool Registar(Guid tenantId, string sessao, string visitante, string tipo, string? caminho, string? titulo, decimal? valor,
        string? encomenda, string? cliente, string? dispositivo, string? sistema, string? origem, DateTime agora)
    {
        var chave = $"{tenantId:N}:{sessao}";
        if (_visitas.Count >= Max && !_visitas.ContainsKey(chave))
        {
            Limpar(agora);
            if (_visitas.Count >= Max) return false; // 18/12: teto real — uma enxurrada de sessões falsas não enche a memória
        }
        var e = _visitas.GetOrAdd(chave, _ => new Estado
        {
            TenantId = tenantId, Sessao = sessao, Visitante = visitante, Inicio = agora, PaginaDesde = agora,
        });
        lock (e)
        {
            e.UltimoSinal = agora;
            e.Escondido = tipo == "saida"; // separador escondido/fechado — volta com o próximo sinal
            e.Cliente = cliente ?? e.Cliente;
            e.Dispositivo ??= dispositivo;
            e.Sistema ??= sistema;
            e.Origem ??= origem;
            if (tipo == "pagina")
            {
                if (caminho != e.Caminho) e.PaginaDesde = agora;
                e.Caminho = caminho; e.Titulo = titulo; e.Paginas++;
            }
            else if (tipo == "ativo" && e.Caminho is null) { e.Caminho = caminho; e.Titulo = titulo; }
            switch (tipo)
            {
                case "carrinho": e.Carrinho = true; break;
                case "checkout": e.Checkout = true; e.Valor = valor ?? e.Valor; break;
                case "pagamento": e.Pagamento = true; e.Valor = valor ?? e.Valor; e.Encomenda = encomenda ?? e.Encomenda; break;
                case "compra": e.Comprou = true; e.Valor = valor ?? e.Valor; e.Encomenda = encomenda ?? e.Encomenda; break;
            }
            if (tipo == "checkout" && !e.AvisoCheckout) { e.AvisoCheckout = true; return true; }
            return false;
        }
    }

    public IReadOnlyList<PresencaDto> Agora(Guid tenantId, DateTime agora)
    {
        Limpar(agora);
        return _visitas.Values.Where(e => e.TenantId == tenantId).Select(e =>
        {
            lock (e)
                return new PresencaDto(e.Sessao, e.Visitante, e.Cliente, e.Caminho, e.Titulo, e.PaginaDesde, e.Inicio, e.UltimoSinal,
                    e.Paginas, e.Dispositivo, e.Sistema, e.Origem, e.Carrinho, e.Checkout, e.Pagamento, e.Comprou, e.Valor, e.Encomenda,
                    !e.Escondido && agora - e.UltimoSinal <= Ativo);
        }).OrderByDescending(p => p.Ativo).ThenByDescending(p => p.UltimoSinal).ToList();
    }

    private void Limpar(DateTime agora)
    {
        foreach (var (k, e) in _visitas)
            if (agora - e.UltimoSinal > Esquecer) _visitas.TryRemove(k, out _);
    }
}
