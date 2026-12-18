using RepairDesk.Core.Enums;

namespace RepairDesk.Core.Entities;

/// <summary>
/// 18/12: quanto tempo uma encomenda ainda por pagar «segura» o stock e o código de desconto. Multibanco: a referência
/// vale 3 dias (+1 de folga); MB WAY: o pedido expira em ~5 min; cartão/Apple/Google Pay (página do ifthenpay): 1 hora.
/// </summary>
public static class ReservaEncomendaLoja
{
    public static readonly TimeSpan Multibanco = TimeSpan.FromDays(4);
    public static readonly TimeSpan MbWay = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan Link = TimeSpan.FromHours(1);

    /// <summary>A encomenda conta como reserva? (paga = sempre; por pagar = só dentro da janela do método).</summary>
    public static bool Reserva(EncomendaLojaEstado estado, string? metodo, DateTime criada, DateTime agora) => estado switch
    {
        EncomendaLojaEstado.AguardaPagamento => agora - criada < (metodo switch { "mb" => Multibanco, "mbway" => MbWay, _ => Link }),
        _ => false,
    };
}
