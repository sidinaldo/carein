using CareIn.Core.Seguranca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using CareIn.Api.Seguranca;
using CareIn.Core.Whatsapp;

namespace CareIn.Api.Controllers;

/// <summary>Os números de WhatsApp da clínica. Só o DONO: parear número e colar credencial da Meta são
/// configuração, não atendimento. Id de outra clínica = 404, igual ao inexistente.
///
/// Não há rota para trocar o canal de uma conexão (escolhido na criação, nunca troca) nem para a
/// clínica ligar o WhatsApp oficial (só o operador, em `api/admin`).</summary>
[ApiController]
[Route("api/conexoes")]
[Authorize(Policy = nameof(Permissao.GerenciarConexoes))]
public class ConexoesController(IServicoConexoes servico) : ControllerBase
{
    [HttpGet]
    public Task<ConexoesDto> Listar(CancellationToken ct) => servico.ListarAsync(ct);

    /// <summary>A lista conferida no provedor. A tela chama UMA vez ao abrir. POST porque corrige o banco.</summary>
    [HttpPost("conferir")]
    public Task<ConexoesDto> Conferir(CancellationToken ct) => servico.ConferirAsync(ct);

    [HttpPost]
    public async Task<IActionResult> Criar([FromBody] NovaConexao nova, CancellationToken ct)
    {
        var id = await servico.CriarAsync(nova, ct);
        return StatusCode(StatusCodes.Status201Created, new { id });
    }

    /// <summary>Só o NOME: `instance_name` é a identidade no provedor e não tem edição.</summary>
    [HttpPut("{id:long}")]
    public async Task<IActionResult> Renomear(long id, [FromBody] RenomearConexao req, CancellationToken ct)
    {
        await servico.RenomearAsync(id, req.Nome, ct);
        return NoContent();
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Remover(long id, CancellationToken ct)
    {
        await servico.RemoverAsync(id, ct);
        return NoContent();
    }

    /// <summary>Estado ao vivo no provedor. A tela chama a cada 3 s enquanto o QR está na frente.</summary>
    [HttpGet("{id:long}/status")]
    public Task<StatusConexaoDto> Status(long id, CancellationToken ct) => servico.StatusAsync(id, ct);

    [HttpPost("{id:long}/conectar")]
    public Task<QrCodeDto> Conectar(long id, CancellationToken ct) => servico.ConectarAsync(id, ct);

    [HttpPost("{id:long}/parear")]
    public Task<QrCodeDto> Parear(long id, [FromBody] PareamentoConexao req, CancellationToken ct) =>
        servico.ParearAsync(id, req.Numero, ct);

    [HttpPost("{id:long}/desconectar")]
    public async Task<IActionResult> Desconectar(long id, CancellationToken ct)
    {
        await servico.DesconectarAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id:long}/reconhecer-troca")]
    public async Task<IActionResult> ReconhecerTroca(long id, CancellationToken ct)
    {
        await servico.ReconhecerTrocaAsync(id, ct);
        return NoContent();
    }

    // ==================================================================== Cloud API
    /// <summary>Troca o token e/ou o app secret. Vazio mantém o guardado: a tela nunca os recebe.</summary>
    [HttpPut("{id:long}/credenciais")]
    public async Task<IActionResult> AtualizarCredenciais(long id, [FromBody] CredenciaisCloud credenciais, CancellationToken ct)
    {
        await servico.AtualizarCredenciaisAsync(id, credenciais, ct);
        return NoContent();
    }

    [HttpPost("{id:long}/testar")]
    public Task<TesteConexaoDto> Testar(long id, CancellationToken ct) => servico.TestarAsync(id, ct);

    /// <summary>Os avisos mais recentes da Meta sobre este número: qualidade, limite, conta.</summary>
    [HttpGet("{id:long}/eventos")]
    public Task<IReadOnlyList<EventoConexaoDto>> Eventos(long id, CancellationToken ct) => servico.EventosAsync(id, ct);

    /// <summary>"Entendi": os avisos ficam lidos, e a faixa vermelha some.</summary>
    [HttpPost("{id:long}/eventos/lidos")]
    public async Task<IActionResult> MarcarEventosLidos(long id, CancellationToken ct)
    {
        await servico.MarcarEventosLidosAsync(id, ct);
        return NoContent();
    }

    /// <summary>"Conectar com a Meta": o código da janela da Meta (vale 30 s), a conta e o número.</summary>
    [HttpPost("meta")]
    public async Task<IActionResult> ConectarPelaMeta([FromBody] ConexaoPelaMeta dados, CancellationToken ct)
    {
        var id = await servico.ConectarPelaMetaAsync(dados, ct);
        return StatusCode(StatusCodes.Status201Created, new { id });
    }

    [HttpPost("{id:long}/meta")]
    public async Task<IActionResult> ReconectarPelaMeta(long id, [FromBody] ReconexaoPelaMeta dados, CancellationToken ct)
    {
        await servico.ReconectarPelaMetaAsync(id, dados, ct);
        return NoContent();
    }
}
