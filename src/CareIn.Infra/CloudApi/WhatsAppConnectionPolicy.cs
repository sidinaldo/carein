using System.Globalization;
using Microsoft.Extensions.Options;

namespace CareIn.Infra.CloudApi;

/// <summary>===================== QUEM PODE CONECTAR PELO APP DO NEXORA (LIB-XX) =====================
///
/// Enquanto o app Meta do CareIn esta em Desenvolvimento, so o portfolio dono dele (a dono do app) conclui
/// o cadastro incorporado: o cliente que tenta recebe um erro da Meta no meio da janela. Esta secao
/// (`MetaWhatsApp`) diz quem pode tentar, e virar `AppIsLive` libera todo mundo sem mudar codigo.
///
///   • `AppIsLive`: o app foi publicado. Libera todas as clínicas e dispensa a conferencia do dono.
///   • `CoexistenceEnabled`: libera "Conectar meu WhatsApp Business atual" (COEX-XX).
///   • `OwnerBusinessId`: o portfolio dono do app. Com o app em Desenvolvimento, so WABA dele entra.
///   • `AllowedTenantIds`: as CLÍNICAS (ids do CareIn) que conectam enquanto o app nao e publicado.
///     Cada item pode trazer varios ids separados por virgula — no deploy, uma variavel so.
///
/// O modo avancado (credenciais do app do proprio cliente) nao passa aqui: ele nao usa o app do
/// CareIn.
/// ===========================================================================================</summary>
public sealed class MetaWhatsAppSettings
{
    public bool AppIsLive { get; set; }
    public bool CoexistenceEnabled { get; set; }
    public string OwnerBusinessId { get; set; } = "";
    public List<string> AllowedTenantIds { get; set; } = [];
}

/// <summary>A regra de quem conecta pelo botao da Meta. Ver `MetaWhatsAppSettings`.</summary>
public interface IWhatsAppConnectionPolicy
{
    /// <summary>A clínica pode concluir o cadastro incorporado.</summary>
    bool CanConnect(long clinicaId);

    /// <summary>A clínica pode conectar o WhatsApp Business do celular (coexistencia).</summary>
    bool CanUseCoexistence(long clinicaId);

    /// <summary>Com o app em Desenvolvimento, o dono da conta (WABA) precisa ser conferido depois da
    /// troca do codigo.</summary>
    bool MustCheckOwner { get; }

    /// <summary>O portfolio dono da conta pode entrar.</summary>
    bool IsOwnerAllowed(string? ownerBusinessId);
}

public sealed class WhatsAppConnectionPolicy(IOptions<MetaWhatsAppSettings> opcoes) : IWhatsAppConnectionPolicy
{
    private readonly MetaWhatsAppSettings config = opcoes.Value;
    private readonly HashSet<long> liberadas = Liberadas(opcoes.Value.AllowedTenantIds);

    public bool CanConnect(long clinicaId)
    {
        if (config.AppIsLive) return true;
        return liberadas.Contains(clinicaId);
    }

    public bool CanUseCoexistence(long clinicaId)
    {
        if (!config.CoexistenceEnabled) return false;
        return CanConnect(clinicaId);
    }

    public bool MustCheckOwner => !config.AppIsLive;

    public bool IsOwnerAllowed(string? ownerBusinessId)
    {
        if (config.AppIsLive) return true;
        if (string.IsNullOrWhiteSpace(ownerBusinessId)) return false;
        if (string.IsNullOrWhiteSpace(config.OwnerBusinessId)) return false;
        return ownerBusinessId.Trim() == config.OwnerBusinessId.Trim();
    }

    /// <summary>"7", "7, 12" ou uma lista: o que nao for numero e ignorado. `internal` para o
    /// estado da Meta (INT-5) contar as mesmas clínicas que a regra libera.</summary>
    internal static HashSet<long> Liberadas(List<string>? itens)
    {
        var ids = new HashSet<long>();
        if (itens == null) return ids;

        foreach (var item in itens)
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            foreach (var parte in item.Split(','))
            {
                long id;
                if (long.TryParse(parte.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out id) && id > 0)
                    ids.Add(id);
            }
        }
        return ids;
    }
}
