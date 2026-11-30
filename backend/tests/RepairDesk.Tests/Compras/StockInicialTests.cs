using RepairDesk.Core.Entities;
using RepairDesk.Core.Enums;
using Xunit;

namespace RepairDesk.Tests.Compras;

/// <summary>30/11: stock anterior ao início de atividade — sem fatura não é «compra sem fatura» nem autoliquidação.</summary>
public class StockInicialTests
{
    [Fact]
    public void Stock_inicial_nao_conta_como_fatura_em_falta_nem_autoliquidacao()
    {
        var d = new CompraDocumento { StockInicial = true, Fornecedor = new Fornecedor { Name = "AliExpress", RegimeIva = RegimeIvaFornecedor.UeAutoliquidacao } };
        Assert.False(d.FaturaEmFalta);
        Assert.False(d.Autoliquidacao);
    }

    [Fact]
    public void Compra_normal_sem_numero_continua_em_falta_e_ue_autoliquida()
    {
        var d = new CompraDocumento { Fornecedor = new Fornecedor { Name = "X", RegimeIva = RegimeIvaFornecedor.UeAutoliquidacao } };
        Assert.True(d.FaturaEmFalta);
        Assert.True(d.Autoliquidacao);
    }
}
