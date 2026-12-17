using CareIn.Core.Entidades;

namespace CareIn.Core;

/// <summary>===================== DE QUAL CLÍNICA É ESTA REQUISIÇÃO =====================
///
/// Adaptado do `IContextoEmpresa` do Nexora. O filtro global do `CareInDbContext` compara toda
/// linha de tenant com <see cref="ClinicaId"/>, então é daqui que sai TODO o isolamento.
///
/// ⚠️ FORA DE REQUISIÇÃO AUTENTICADA (login, webhook, job) O VALOR É 0, e o filtro devolve vazio
/// em silêncio. Nesses pontos o código precisa de `IgnoreQueryFilters()` MAIS um `Where` explícito
/// por clínica, ou de um job que assuma a clínica pelo <see cref="ContextoDeFundo"/>.
/// ======================================================================</summary>
public interface IContextoClinica
{
    /// <summary>Id da clínica (tenant). 0 quando não há clínica no contexto.</summary>
    long ClinicaId { get; }

    /// <summary>Id do usuário logado. 0 fora de requisição autenticada.</summary>
    long UsuarioId { get; }

    /// <summary>Papel do usuário logado, ou nulo fora de requisição autenticada. A autorização
    /// principal é a política da rota; isto serve às regras de serviço (ex.: o último dono).</summary>
    PapelUsuario? Papel { get; }

    bool EstaAutenticado => ClinicaId != 0;
}
