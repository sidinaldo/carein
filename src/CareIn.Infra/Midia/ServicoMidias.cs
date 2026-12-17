using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using CareIn.Infra.Servicos;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Midia;

/// <summary>O ÚNICO caminho de leitura de uma mídia guardada: requisição autenticada, filtro da clínica
/// (a de outra clínica é 404, igual à inexistente), e só com o arquivo dentro da retenção. Cada
/// download fica na trilha — é dado de paciente.</summary>
public class ServicoMidias(
    CareInDbContext db, IContextoClinica contexto, IArmazenamentoMidia armazenamento, TimeProvider relogio)
    : IServicoMidias
{
    public async Task<ArquivoParaBaixar> AbrirAsync(long mensagemId, CancellationToken ct)
    {
        var a = await db.Midias.AsNoTracking()
            .Where(x => x.MensagemId == mensagemId && x.Estado == EstadoMidia.Baixada)
            .Select(x => new { x.Chave, x.Mime })
            .FirstOrDefaultAsync(ct)
            ?? throw new NaoEncontradoException("Anexo não encontrado.");

        var conteudo = armazenamento.Abrir(contexto.ClinicaId, a.Chave!)
            ?? throw new NaoEncontradoException("Anexo não encontrado.");

        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId,
            AcoesTrilha.MidiaBaixada, $"mensagem:{mensagemId}");
        await db.SaveChangesAsync(ct);

        return new ArquivoParaBaixar(conteudo, a.Mime!, $"anexo-{mensagemId}{Extensao(a.Mime!)}");
    }

    /// <summary>O nome do arquivo é nosso, nunca o que o paciente mandou: o original vai para o
    /// cabeçalho e não pode carregar nada.</summary>
    private static string Extensao(string mime) => mime switch
    {
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        "image/webp" => ".webp",
        "audio/ogg" => ".ogg",
        "audio/mpeg" => ".mp3",
        "audio/mp4" => ".m4a",
        "audio/amr" => ".amr",
        "video/mp4" => ".mp4",
        "video/3gpp" => ".3gp",
        "application/pdf" => ".pdf",
        _ => ""
    };
}
