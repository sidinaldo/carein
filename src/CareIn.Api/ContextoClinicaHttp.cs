using CareIn.Api.Seguranca;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;

namespace CareIn.Api;

/// <summary>Lê clínica, usuário e papel do token. Sem token, cai para o <see cref="ContextoDeFundo"/>
/// — que também é 0, a não ser que um job tenha assumido uma clínica nesta rodada.
///
/// ⚠️ 0 = SEM CLÍNICA = o filtro global devolve VAZIO, em silêncio. Token sem clínica nem chega
/// aqui (a `ConferenciaDeSessao` recusa e loga); um job que esqueça de assumir a clínica, sim —
/// e é por isso que este contexto também avisa no log quando vê um usuário autenticado sem ela.</summary>
public sealed class ContextoClinicaHttp(
    IHttpContextAccessor acessor, ContextoDeFundo fundo, ILogger<ContextoClinicaHttp> log) : IContextoClinica
{
    public long ClinicaId
    {
        get
        {
            var usuario = acessor.HttpContext?.User;
            var id = ClaimsDoToken.ClinicaDe(usuario);
            if (id != 0) return id;
            if (usuario?.Identity?.IsAuthenticated == true)
                log.LogWarning("Usuário autenticado sem clínica no token: toda consulta volta vazia.");
            return fundo.ClinicaId;
        }
    }

    public long UsuarioId
    {
        get
        {
            var id = ClaimsDoToken.UsuarioDe(acessor.HttpContext?.User);
            return id != 0 ? id : fundo.UsuarioId;
        }
    }

    public PapelUsuario? Papel => ClaimsDoToken.PapelDe(acessor.HttpContext?.User) ?? fundo.Papel;

    /// <summary>As exceções que a `ConferenciaDeSessao` achou para esta sessão (cache de 30 s, apagado
    /// quando o dono muda algo).</summary>
    public IReadOnlyDictionary<Permissao, bool>? ExcecoesDePermissao =>
        acessor.HttpContext?.Items[ConferenciaDeSessao.ItemExcecoes] as IReadOnlyDictionary<Permissao, bool>;
}
