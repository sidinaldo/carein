using CareIn.Core.Servicos;

namespace CareIn.Infra.Evolution;

/// <summary>O cliente da Evolution quando ela não está configurada neste ambiente: nenhuma chamada sai
/// para a rede, e quem chamou recebe a recusa esperada (sai como `{ "erro": ... }`, nunca 500).</summary>
public sealed class EvolutionDesligada : DelegatingHandler
{
    public const string Mensagem = "O WhatsApp por QR Code ainda não está disponível. Fale com o suporte do CareIn para ativar.";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        throw new RegraDeNegocioException(Mensagem);
}
