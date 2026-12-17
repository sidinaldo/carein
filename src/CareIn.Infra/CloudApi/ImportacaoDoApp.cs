using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;

namespace CareIn.Infra.CloudApi;

/// <summary>===================== O PEDIDO DA AGENDA E DO HISTORICO DO APP (COEX-XX) =====================
///
/// Numa conexao em coexistencia, pede a Meta a agenda (`smb_app_state_sync`) e o historico (`history`)
/// do app WhatsApp Business. O resultado chega pelos webhooks, aos pedacos.
///
/// ⚠️ A META SO ACEITA ATE 24H DEPOIS DA CONEXAO. O pedido sai logo depois de gravar a conexao; se
/// falhar, a conexao FICA (o token vale, o numero funciona), e a conferencia das conexoes tenta de
/// novo a cada rodada ate o prazo. Vencido, registra um evento na conexao e desiste.
///
/// Nunca lanca: quem chama e a conexao recem-gravada e o agendador.
/// ==============================================================================================</summary>
public class ImportacaoDoApp(
    CareInDbContext db, IClienteCloudApi cloud, CifraSegredos cifra, TimeProvider relogio,
    ILogger<ImportacaoDoApp> log)
{
    /// <summary>O titulo do evento de quando o prazo venceu sem o pedido sair. E tambem a trava: com o
    /// evento gravado, a conexao nao e tentada de novo.</summary>
    public const string TituloPrazoVencido = "O histórico do app não pôde ser pedido à Meta";

    /// <summary>Pede a agenda e depois o historico. Grava `importacao_pedida_em` so se os dois sairem.</summary>
    public async Task<bool> PedirAsync(long conexaoId, string phoneNumberId, string token, CancellationToken ct)
    {
        try
        {
            await cloud.PedirSincronizacaoAsync(phoneNumberId, "smb_app_state_sync", token, ct);
            await cloud.PedirSincronizacaoAsync(phoneNumberId, "history", token, ct);
        }
        catch (IntegracaoWhatsAppException ex)
        {
            // O token nunca vai para o log: so a frase da Meta, ja traduzida.
            log.LogWarning("Conexao {Conexao}: a Meta recusou o pedido da agenda/historico do app: {Motivo}",
                conexaoId, ex.Message);
            return false;
        }

        var agora = relogio.GetUtcNow().UtcDateTime;
        await db.Conexoes.IgnoreQueryFilters()
            .Where(c => c.Id == conexaoId)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.ImportacaoPedidaEm, agora), ct);
        return true;
    }

    /// <summary>As conexoes em coexistencia com o pedido pendente: tenta de novo dentro das 24h; vencido
    /// o prazo, registra o evento uma vez. Devolve quantos pedidos sairam.</summary>
    public async Task<int> RetomarPendentesAsync(CancellationToken ct)
    {
        var pendentes = await db.Conexoes.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Coexistencia && c.ImportacaoPedidaEm == null && c.ParceiroRemovidoEm == null
                     && c.Status == StatusConexao.Conectado && c.ConectadoEm != null
                     && c.PhoneNumberId != null && c.AccessTokenCifrado != null)
            .Select(c => new { c.Id, c.ClinicaId, c.PhoneNumberId, c.AccessTokenCifrado, c.ConectadoEm })
            .ToListAsync(ct);

        var agora = relogio.GetUtcNow().UtcDateTime;
        var pedidos = 0;
        foreach (var c in pendentes)
        {
            // So o evento DESTA conexao a Meta trava: reconectar abre outra janela de 24h.
            var jaDesistiu = await db.EventosConexao.IgnoreQueryFilters()
                .AnyAsync(e => e.ConexaoId == c.Id && e.Titulo == TituloPrazoVencido
                            && e.CriadoEm >= c.ConectadoEm, ct);
            if (jaDesistiu) continue;

            if (!Coexistencia.DentroDoPrazo(c.ConectadoEm!.Value, agora))
            {
                db.EventosConexao.Add(new EventoConexao
                {
                    ClinicaId = c.ClinicaId,
                    ConexaoId = c.Id,
                    Tipo = TipoEventoConexao.Coexistencia,
                    Severidade = SeveridadeEvento.Atencao,
                    Titulo = TituloPrazoVencido,
                    Detalhe = "A Meta só entrega a agenda e o histórico do app até 24 horas depois da conexão. "
                            + "Para tentar de novo, clique em Reconectar com a Meta.",
                    PayloadBruto = "{}"
                });
                await db.SaveChangesAsync(ct);
                continue;
            }

            string token;
            try
            {
                token = cifra.Decifrar(c.AccessTokenCifrado!, FinalidadeSegredo.AccessToken);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                log.LogWarning("Conexao {Conexao}: o token nao decifrou para pedir o historico do app.", c.Id);
                continue;
            }

            if (await PedirAsync(c.Id, c.PhoneNumberId!, token, ct)) pedidos++;
        }
        return pedidos;
    }
}
