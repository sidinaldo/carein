using Microsoft.EntityFrameworkCore;
using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;

namespace CareIn.Infra.Servicos;

/// <summary>A visão do OPERADOR SoftIO (rota admin, `X-Chave-Admin`): os avisos críticos da Meta ainda
/// não lidos e as conexões que receberam mensagem só com LID, de TODAS as clínicas (decisões do Muse
/// no bloco 3). Fora de clínica por definição: `IgnoreQueryFilters` de propósito, e só leitura.
/// Nenhum conteúdo de mensagem sai daqui — só a conexão, a clínica e o aviso da Meta.</summary>
public class AlertasWhatsappDoOperador(CareInDbContext db)
{
    public const int Maximo = 200;

    public async Task<AlertasWhatsappDto> LerAsync(CancellationToken ct)
    {
        var criticos = await (
                from e in db.EventosConexao.IgnoreQueryFilters()
                join c in db.Conexoes.IgnoreQueryFilters() on new { Id = e.ConexaoId, e.ClinicaId } equals new { c.Id, c.ClinicaId }
                join cl in db.Clinicas on e.ClinicaId equals cl.Id
                where e.Severidade == SeveridadeEvento.Critico && e.LidoEm == null
                orderby e.CriadoEm descending, e.Id descending
                select new AlertaCriticoDto(cl.Id, cl.Nome, c.Id, c.Nome, e.Titulo, e.Detalhe, e.CriadoEm))
            .Take(Maximo)
            .ToListAsync(ct);

        var soLid = await (
                from c in db.Conexoes.IgnoreQueryFilters()
                join cl in db.Clinicas on c.ClinicaId equals cl.Id
                where c.MensagensSoLid > 0
                orderby c.MensagemSoLidEm descending
                select new ConexaoSoLidDto(cl.Id, cl.Nome, c.Id, c.Nome, c.MensagensSoLid, c.MensagemSoLidEm))
            .Take(Maximo)
            .ToListAsync(ct);

        return new AlertasWhatsappDto(criticos, soLid);
    }
}
