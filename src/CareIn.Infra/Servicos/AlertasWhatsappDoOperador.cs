using System.Globalization;
using Microsoft.EntityFrameworkCore;
using CareIn.Core.Tempo;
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
                select new { ClinicaId = cl.Id, Clinica = cl.Nome, cl.FusoHorario, ConexaoId = c.Id, Conexao = c.Nome, e.Titulo, e.Detalhe, e.CriadoEm })
            .Take(Maximo)
            .ToListAsync(ct);

        var soLid = await (
                from c in db.Conexoes.IgnoreQueryFilters()
                join cl in db.Clinicas on c.ClinicaId equals cl.Id
                where c.MensagensSoLid > 0
                orderby c.MensagemSoLidEm descending
                select new { ClinicaId = cl.Id, Clinica = cl.Nome, cl.FusoHorario, ConexaoId = c.Id, Conexao = c.Nome, c.MensagensSoLid, c.MensagemSoLidEm })
            .Take(Maximo)
            .ToListAsync(ct);

        return new AlertasWhatsappDto(
            criticos.Select(a => new AlertaCriticoDto(a.ClinicaId, a.Clinica, a.ConexaoId, a.Conexao, a.Titulo, a.Detalhe, Hora(a.CriadoEm, a.FusoHorario))).ToList(),
            soLid.Select(c => new ConexaoSoLidDto(c.ClinicaId, c.Clinica, c.ConexaoId, c.Conexao, c.MensagensSoLid,
                c.MensagemSoLidEm is { } em ? Hora(em, c.FusoHorario) : null)).ToList());
    }

    private static string Hora(DateTime utc, string fuso) =>
        HorarioDaClinica.ParaLocal(utc, fuso).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
