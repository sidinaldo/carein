using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Whatsapp;

/// <summary>O banco do `EnviadorMensagem`. A clínica vem EXPLÍCITA na `NovaSaida` (a automática roda
/// fora de requisição, com o contexto em 0): toda consulta usa `IgnoreQueryFilters()` + a clínica.</summary>
public sealed class DadosEnvio(CareInDbContext db, TimeProvider relogio, IAvisosAoVivo? avisos = null) : IDadosEnvio
{
    private DateTime Agora => relogio.GetUtcNow().UtcDateTime;

    public async Task<long> GravarAsync(NovaSaida saida, CancellationToken ct)
    {
        var agora = Agora;
        var linha = new Mensagem
        {
            ClinicaId = saida.ClinicaId,
            ConversaId = saida.ConversaId,
            ConexaoId = saida.ConexaoId,
            InstanceName = saida.InstanceName,
            Direcao = DirecaoMensagem.Saida,
            Texto = saida.Anexo is not null && string.IsNullOrWhiteSpace(saida.Texto) ? null : saida.Texto,
            Origem = saida.Origem,
            TipoMidia = saida.Anexo?.Tipo ?? TipoMidia.Nenhum,
            MidiaMime = saida.Anexo?.Mime,
            MidiaNome = saida.Anexo?.NomeArquivo,
            EnviadaPor = saida.EnviadaPor,
            ModeloId = saida.ModeloId,
            Ack = 1,
            CriadoEm = agora,
            GravadaEm = agora
        };

        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        db.Mensagens.Add(linha);
        await db.SaveChangesAsync(ct);
        ArquivoMidia? arquivo = null;
        if (saida.Anexo is { } a)
        {
            // O arquivo que saiu fica como o que chega: privado, da clínica, com a mesma retenção.
            arquivo = new ArquivoMidia
            {
                ClinicaId = saida.ClinicaId, MensagemId = linha.Id, Estado = EstadoMidia.Baixada, Mime = a.Mime,
                TamanhoBytes = a.TamanhoBytes, Sha256 = a.Sha256, Chave = a.Chave, CriadoEm = agora, BaixadaEm = agora,
                ExpiraEm = a.ExpiraEm
            };
            db.Midias.Add(arquivo);
            await db.SaveChangesAsync(ct);
        }

        // A conversa em dia: a resposta da equipe é a mensagem mais recente e atende a espera.
        var previa = RecepcaoMensagem.Previa(linha.Texto,
            saida.Anexo is { } an ? new MidiaAnunciada(an.Tipo, an.Mime, an.NomeArquivo) : null);
        var manual = saida.Origem == OrigemMensagem.Manual;
        await db.Conversas.IgnoreQueryFilters()
            .Where(c => c.Id == saida.ConversaId && c.ClinicaId == saida.ClinicaId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.UltimaMensagemEm, agora)
                .SetProperty(c => c.UltimaMensagemDirecao, DirecaoMensagem.Saida)
                .SetProperty(c => c.UltimaMensagemPrevia, previa)
                .SetProperty(c => c.AguardandoDesde, c => manual ? null : c.AguardandoDesde)
                .SetProperty(c => c.NaoLidas, c => manual ? 0 : c.NaoLidas), ct);

        if (tx is not null) await tx.CommitAsync(ct);
        db.Entry(linha).State = EntityState.Detached;
        if (arquivo is not null) db.Entry(arquivo).State = EntityState.Detached;
        await Avisar(saida.ClinicaId);
        return linha.Id;
    }

    public Task IniciarAsync(long mensagemId, CancellationToken ct) =>
        Linha(mensagemId).ExecuteUpdateAsync(s => s
            .SetProperty(m => m.EnvioIniciadoEm, Agora)
            .SetProperty(m => m.Tentativas, m => m.Tentativas + 1), ct);

    public async Task ConfirmarAsync(long mensagemId, string waMessageId, CancellationToken ct)
    {
        var agora = Agora;
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;

        var nossa = await Linha(mensagemId).Select(m => new { m.InstanceName, m.ClinicaId }).FirstAsync(ct);

        // ===== O ECO QUE CHEGOU PRIMEIRO =====
        // O webhook do próprio envio (fromMe / status) pode chegar antes desta confirmação e gravar
        // uma linha sem origem com o mesmo id do WhatsApp. A mensagem é UMA: o eco sai, e a nossa
        // (com quem enviou e o template) fica com o id.
        await db.Mensagens.IgnoreQueryFilters()
            .Where(m => m.ClinicaId == nossa.ClinicaId && m.InstanceName == nossa.InstanceName
                        && m.WaMessageId == waMessageId && m.Id != mensagemId
                        && m.Origem == null && m.Direcao == DirecaoMensagem.Saida
                        && !db.Midias.IgnoreQueryFilters().Any(a => a.MensagemId == m.Id))
            .ExecuteDeleteAsync(ct);

        await Linha(mensagemId).ExecuteUpdateAsync(s => s
            .SetProperty(m => m.WaMessageId, waMessageId)
            .SetProperty(m => m.EnviadaEm, agora)
            .SetProperty(m => m.Ack, m => m.Ack == null || m.Ack < 2 ? (short)2 : m.Ack)
            .SetProperty(m => m.Erro, (string?)null), ct);

        if (tx is not null) await tx.CommitAsync(ct);
        await Avisar(nossa.ClinicaId);
    }

    public async Task RegistrarFalhaAsync(long mensagemId, string erro, CancellationToken ct)
    {
        await Linha(mensagemId).Where(m => m.EnviadaEm == null).ExecuteUpdateAsync(s => s
            .SetProperty(m => m.Erro, erro)
            .SetProperty(m => m.Ack, (short)0), ct);
        await AvisarDaMensagem(mensagemId, ct);
    }

    public async Task DescartarAsync(long mensagemId, string motivo, CancellationToken ct)
    {
        await Linha(mensagemId).ExecuteUpdateAsync(s => s
            .SetProperty(m => m.Erro, motivo)
            .SetProperty(m => m.DescartadaEm, Agora)
            .SetProperty(m => m.Ack, (short?)null), ct);
        await AvisarDaMensagem(mensagemId, ct);
    }

    private Task Avisar(long clinicaId) => avisos?.ConversasMudaramAsync(clinicaId) ?? Task.CompletedTask;

    private async Task AvisarDaMensagem(long mensagemId, CancellationToken ct)
    {
        if (avisos is null) return;
        var clinica = await Linha(mensagemId).Select(m => m.ClinicaId).FirstOrDefaultAsync(ct);
        if (clinica != 0) await avisos.ConversasMudaramAsync(clinica);
    }

    private IQueryable<Mensagem> Linha(long id) => db.Mensagens.IgnoreQueryFilters().Where(m => m.Id == id);
}
