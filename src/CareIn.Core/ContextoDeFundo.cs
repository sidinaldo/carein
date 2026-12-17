using CareIn.Core.Entidades;

namespace CareIn.Core;

/// <summary>A clínica que um JOB assumiu nesta rodada (padrão do Nexora).
///
/// Um job que precisa rodar o MESMO código de uma tela (dezenas de consultas escritas para um
/// tenant) assume a clínica aqui, e daí para baixo o filtro global protege do mesmo jeito que numa
/// requisição. Para duas ou três consultas, prefira `IgnoreQueryFilters()` + `Where` por clínica.
///
/// ⚠️ Escopo por rodada (Scoped). Uma requisição HTTP autenticada nunca lê isto: o contexto só cai
/// para cá quando não há usuário no `HttpContext`.</summary>
public sealed class ContextoDeFundo
{
    public long ClinicaId { get; private set; }
    public long UsuarioId { get; private set; }
    public PapelUsuario? Papel { get; private set; }

    public void Assumir(long clinicaId, long usuarioId = 0, PapelUsuario? papel = null)
    {
        ClinicaId = clinicaId;
        UsuarioId = usuarioId;
        Papel = papel;
    }
}
