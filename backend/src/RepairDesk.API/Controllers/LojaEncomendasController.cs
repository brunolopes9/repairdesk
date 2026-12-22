using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RepairDesk.Services.Loja;

namespace RepairDesk.API.Controllers;

/// <summary>Sprint 656: encomendas da loja online — só o dono (Admin).</summary>
[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/loja/encomendas")]
public sealed class LojaEncomendasController : ControllerBase
{
    private readonly IEncomendaLojaService _service;
    public LojaEncomendasController(IEncomendaLojaService service) => _service = service;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<EncomendaLojaDto>>> List(CancellationToken ct) => Ok(await _service.ListAsync(ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<EncomendaLojaDto>> Get(Guid id, CancellationToken ct) => Ok(await _service.GetAsync(id, ct));

    [HttpPut("{id:guid}/estado")]
    public async Task<ActionResult<EncomendaLojaDto>> MudarEstado(Guid id, [FromBody] MudarEstadoEncomendaRequest req, CancellationToken ct)
        => Ok(await _service.MudarEstadoAsync(id, req, ct));

    /// <summary>14/12: emite a fatura-recibo no Moloni com os dados da encomenda (não envia).</summary>
    [HttpPost("{id:guid}/fatura")]
    public async Task<ActionResult<EncomendaLojaDto>> EmitirFatura(Guid id, CancellationToken ct) => Ok(await _service.EmitirFaturaAsync(id, ct));

    /// <summary>22/12: a fatura que «Emitir» vai criar — para rever antes (não emite).</summary>
    [HttpGet("{id:guid}/fatura/previa")]
    public async Task<ActionResult<RepairDesk.Services.Moloni.MoloniPreviaDto>> PreVisualizarFatura(Guid id, CancellationToken ct)
        => Ok(await _service.PreVisualizarFaturaAsync(id, ct));

    /// <summary>14/12: envia a fatura (PDF em anexo) ao cliente.</summary>
    [HttpPost("{id:guid}/fatura/enviar")]
    public async Task<ActionResult<EncomendaLojaDto>> EnviarFatura(Guid id, CancellationToken ct) => Ok(await _service.EnviarFaturaAsync(id, ct));

    /// <summary>14/12: manda ao dono os emails de exemplo (confirmada, fatura, enviada, entregue, Multibanco).</summary>
    [HttpPost("emails-teste")]
    public async Task<ActionResult<EmailsTesteResultado>> EmailsTeste([FromBody] EmailsTesteRequest req, CancellationToken ct)
        => Ok(await _service.EmailsTesteAsync(req, ct));
}

/// <summary>14/12/2026: códigos de desconto da loja online — só o dono (Admin).</summary>
[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/loja/descontos")]
public sealed class LojaDescontosController : ControllerBase
{
    private readonly ICodigoDescontoService _service;
    public LojaDescontosController(ICodigoDescontoService service) => _service = service;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CodigoDescontoDto>>> List(CancellationToken ct) => Ok(await _service.ListAsync(ct));

    [HttpPost]
    public async Task<ActionResult<CodigoDescontoDto>> Criar([FromBody] CodigoDescontoWriteRequest req, CancellationToken ct) => Ok(await _service.CriarAsync(req, ct));

    [HttpPut("{id:guid}/ativo")]
    public async Task<ActionResult<CodigoDescontoDto>> Ativar(Guid id, [FromBody] AtivarCodigoRequest req, CancellationToken ct)
        => Ok(await _service.AtivarAsync(id, req.Ativo, ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Apagar(Guid id, CancellationToken ct)
    {
        await _service.ApagarAsync(id, ct);
        return NoContent();
    }
}
