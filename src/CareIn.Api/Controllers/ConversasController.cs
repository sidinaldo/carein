using CareIn.Core.Seguranca;
using CareIn.Api.Seguranca;
using CareIn.Core.Whatsapp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>A caixa de conversas da recepção. A regra de envio (janela de 24h, oficial fora do plano,
/// template) é do serviço: a tela recebe pronto o que dá para mandar. Conversa de outra clínica = 404.</summary>
[ApiController]
[Route("api/conversas")]
[Authorize(Policy = nameof(Permissao.AtenderConversas))]
public class ConversasController(IServicoConversas servico) : ControllerBase
{
    [HttpGet]
    /// <summary>`busca` = nome (do perfil ou do paciente com o número, com ou sem acento) ou pedaço do telefone.</summary>
    public Task<PaginaConversasDto> Listar([FromQuery] int pagina = 1, [FromQuery] string? busca = null, CancellationToken ct = default) =>
        servico.ListarAsync(pagina, busca, ct);

    /// <summary>`antes` = id da mensagem mais antiga já na tela, para carregar as anteriores.</summary>
    [HttpGet("{id:long}")]
    public Task<ConversaDto> Obter(long id, [FromQuery] long? antes, CancellationToken ct) =>
        servico.ObterAsync(id, antes, ct);

    [HttpPost("{id:long}/lida")]
    public async Task<IActionResult> MarcarLida(long id, CancellationToken ct)
    {
        await servico.MarcarLidaAsync(id, ct);
        return NoContent();
    }

    /// <summary>200 também quando o WhatsApp recusou: a linha fica na conversa com o erro, e o
    /// `resultado` diz o que aconteceu. 409 = nem foi tentado (janela fechada, oficial fora do plano).</summary>
    [HttpPost("{id:long}/mensagens")]
    public Task<EnvioDto> EnviarTexto(long id, [FromBody] NovaMensagemTexto nova, CancellationToken ct) =>
        servico.EnviarTextoAsync(id, nova, ct);

    [HttpPost("{id:long}/modelo")]
    public Task<EnvioDto> EnviarModelo(long id, [FromBody] NovaMensagemModelo nova, CancellationToken ct) =>
        servico.EnviarModeloAsync(id, nova, ct);

    /// <summary>Multipart: `arquivo` (foto, PDF ou áudio) e `legenda`. Mesmo contrato do texto: 200
    /// também quando o WhatsApp recusou; 400/409 = nem foi tentado, com a frase do motivo.</summary>
    [HttpPost("{id:long}/anexos")]
    [RequestSizeLimit(17 * 1024 * 1024)]
    public async Task<EnvioDto> EnviarAnexo(long id, [FromForm] IFormFile? arquivo, [FromForm] string? legenda, CancellationToken ct)
    {
        if (arquivo is null) throw new CareIn.Core.Servicos.RegraDeNegocioException("Escolha o arquivo.");
        if (arquivo.Length > ValidadorMidia.TamanhoMaximoBytes)
            throw new CareIn.Core.Servicos.RegraDeNegocioException(
                $"O arquivo tem {ValidadorMidia.Megas(arquivo.Length)} MB, acima do limite de "
                + $"{ValidadorMidia.Megas(ValidadorMidia.TamanhoMaximoBytes)} MB do WhatsApp.");
        using var m = new MemoryStream();
        await arquivo.CopyToAsync(m, ct);
        return await servico.EnviarAnexoAsync(id, new AnexoParaEnviar(m.ToArray(), arquivo.FileName, arquivo.ContentType, legenda), ct);
    }

    [HttpPut("{id:long}/opt-out")]
    public async Task<IActionResult> OptOut(long id, [FromBody] AlteracaoOptOut alteracao, CancellationToken ct)
    {
        await servico.AlterarOptOutAsync(id, alteracao, ct);
        return NoContent();
    }
}
