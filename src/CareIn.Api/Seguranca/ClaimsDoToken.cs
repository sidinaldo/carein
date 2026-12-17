using System.Security.Claims;
using CareIn.Core.Entidades;

namespace CareIn.Api.Seguranca;

/// <summary>===================== OS CLAIMS SE LEEM NUM LUGAR SÓ =====================
///
/// O JwtBearer roda com `MapInboundClaims = false`: os nomes chegam exatamente como o
/// <see cref="GeradorToken"/> escreveu (`sub`, `role`, `clinica_id`). No Nexora o remapeamento
/// padrão (sub → NameIdentifier) já deixou a coluna de autoria NULL em silêncio; aqui ele não
/// existe, e toda leitura passa por esta classe — rota, serviço e rate limit leem igual.
/// ======================================================================</summary>
public static class ClaimsDoToken
{
    public const string Usuario = "sub";
    public const string Nome = "name";
    public const string Email = "email";
    public const string Papel = "role";
    public const string Clinica = "clinica_id";
    public const string VersaoSessao = "sv";

    public static long ClinicaDe(ClaimsPrincipal? u) =>
        long.TryParse(u?.FindFirstValue(Clinica), out var id) && id > 0 ? id : 0;

    public static long UsuarioDe(ClaimsPrincipal? u) =>
        long.TryParse(u?.FindFirstValue(Usuario), out var id) && id > 0 ? id : 0;

    public static PapelUsuario? PapelDe(ClaimsPrincipal? u) => Papeis.DoTexto(u?.FindFirstValue(Papel));

    public static int? VersaoSessaoDe(ClaimsPrincipal? u) =>
        int.TryParse(u?.FindFirstValue(VersaoSessao), out var v) ? v : null;
}
