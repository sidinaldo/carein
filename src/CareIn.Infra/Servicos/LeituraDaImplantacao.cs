using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>Os passos de uma clínica e quando ela concluiu o último. `UltimoAvanco` em UTC.</summary>
public sealed record AndamentoDaImplantacao(IReadOnlyList<PassoOnboarding> Passos, DateTime UltimoAvanco)
{
    public IEnumerable<PassoOnboarding> Obrigatorios => Passos.Where(p => !p.Opcional);
    public bool Concluido => Obrigatorios.All(p => p.Feito);
}

/// <summary>===================== OS PASSOS DA IMPLANTAÇÃO: DERIVADOS, NÃO GUARDADOS =====================
/// Cada passo é uma pergunta ao estado real: o WhatsApp que cai volta a acender o passo sozinho. É a MESMA
/// leitura para o dono (a tela guiada e o cartão da Clínica) e para o operador (onde cada clínica parou).
///
/// A ordem é a da implantação: o WhatsApp vem logo depois de quem atende e dos horários, porque o que a
/// clínica compra é o lembrete, e a consulta de teste depende do número conectado.
///
/// ⚠️ Roda também sem clínica no contexto (operador): `IgnoreQueryFilters` com a clínica explícita em tudo.
/// =============================================================================================</summary>
public static class LeituraDaImplantacao
{
    public static async Task<IReadOnlyDictionary<long, AndamentoDaImplantacao>> DasClinicasAsync(
        CareInDbContext db, IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        var linhas = await db.Clinicas.IgnoreQueryFilters().AsNoTracking().Where(c => ids.Contains(c.Id))
            .Select(c => new
            {
                c.Id, c.CriadoEm, TemTelefone = c.Telefone != null && c.Telefone != "",
                TelefoneEm = db.EventosAcesso.Where(e => e.ClinicaId == c.Id && e.Acao == AcoesTrilha.ClinicaAlterada).Min(e => (DateTime?)e.Quando),
                TiposEm = db.TiposConsulta.Where(t => t.ClinicaId == c.Id && t.Ativo).Min(t => (DateTime?)t.CriadoEm),
                QuemAtendeEm = db.Profissionais.Where(p => p.ClinicaId == c.Id && p.Ativo).Min(p => (DateTime?)p.CriadoEm),
                SemHorario = db.Profissionais.Any(p => p.ClinicaId == c.Id && p.Ativo
                    && !db.GradeTurnos.Any(g => g.ClinicaId == c.Id && g.ProfissionalId == p.Id)),
                HorarioEm = db.EventosAcesso.Where(e => e.ClinicaId == c.Id && e.Acao == AcoesTrilha.GradeAlterada).Min(e => (DateTime?)e.Quando),
                WhatsappEm = db.Conexoes.Where(x => x.ClinicaId == c.Id && x.Status == StatusConexao.Conectado && x.ProblemaConferencia == null)
                    .Min(x => (DateTime?)x.CriadoEm),
                ContatosEm = db.ImportacoesContatos.Where(i => i.ClinicaId == c.Id && i.DesfeitaEm == null).Min(i => (DateTime?)i.CriadoEm),
                EquipeEm = db.Usuarios.Where(u => u.ClinicaId == c.Id && u.Ativo && u.Papel == PapelUsuario.Recepcionista).Min(u => (DateTime?)u.CriadoEm),
                AgendaParada = db.ImportacoesAgenda.Any(i => i.ClinicaId == c.Id && i.DesfeitaEm == null && i.LiberadaEm == null),
                // Só fica feito depois que o dono confere: até lá os lembretes dela estão parados.
                AgendaEm = db.ImportacoesAgenda.Where(i => i.ClinicaId == c.Id && i.DesfeitaEm == null).Min(i => i.LiberadaEm),
                // A consulta importada não prova o caminho de marcar e lembrar.
                ConsultaEm = db.Consultas.Where(x => x.ClinicaId == c.Id && x.ImportacaoAgendaId == null).Min(x => (DateTime?)x.CriadoEm),
                // Apagar o teste não desfaz o passo: ele já foi feito.
                TesteEm = db.EventosAcesso.Where(e => e.ClinicaId == c.Id && e.Acao == AcoesTrilha.ConsultaDeTesteMarcada).Min(e => (DateTime?)e.Quando)
            }).ToListAsync(ct);

        return linhas.ToDictionary(l => l.Id, l =>
        {
            var horarios = l.QuemAtendeEm is not null && !l.SemHorario;
            (PassoOnboarding Passo, DateTime? Em)[] passos =
            [
                (new("tipo_consulta", "Conferir o tipo de clínica e as consultas", l.TiposEm is not null, "Tipo de clínica"), l.TiposEm),
                (new("dados_clinica", "Preencher o telefone de contato da clínica", l.TemTelefone, "Telefone da clínica"), l.TelefoneEm),
                (new("profissional", "Cadastrar quem atende", l.QuemAtendeEm is not null, "Quem atende"), l.QuemAtendeEm),
                (new("grade", "Montar os horários de quem atende", horarios, "Horários"), l.HorarioEm),
                (new("whatsapp", "Conectar o WhatsApp da clínica", l.WhatsappEm is not null, "WhatsApp"), l.WhatsappEm),
                (new("contatos", "Importar os contatos dos pacientes", l.ContatosEm is not null, "Contatos", Opcional: true), l.ContatosEm),
                (new("agenda_marcada", "Importar a agenda já marcada", l.AgendaEm is not null && !l.AgendaParada, "Agenda marcada", Opcional: true,
                    Pendencia: l.AgendaParada ? "Falta conferir" : null), l.AgendaEm),
                (new("equipe", "Convidar a recepção", l.EquipeEm is not null, "Recepção", Opcional: true), l.EquipeEm),
                (new("consulta_teste", "Marcar uma consulta de teste", l.ConsultaEm is not null || l.TesteEm is not null, "Consulta de teste"), l.TesteEm ?? l.ConsultaEm)
            ];
            var ultimo = passos.Where(p => p.Passo.Feito && p.Em is not null).Select(p => p.Em!.Value).Append(l.CriadoEm).Max();
            return new AndamentoDaImplantacao(passos.Select(p => p.Passo).ToList(), ultimo);
        });
    }
}
