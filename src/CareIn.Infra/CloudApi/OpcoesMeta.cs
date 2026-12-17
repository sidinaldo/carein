namespace CareIn.Infra.CloudApi;

/// <summary>===================== O APP DO NEXORA NA META (cadastro incorporado) =====================
///
/// O botão "Conectar com a Meta" usa UM app só, o do CareIn, para todos os clientes: o cliente entra
/// com o Facebook, escolhe o número, e o CareIn troca o código que a Meta devolve pelo token da
/// empresa dele. Sem colar credencial nenhuma.
///
/// Vem da seção `Meta` (no deploy, `META_APP_ID`, `META_APP_SECRET`, `META_CONFIG_ID` e
/// `META_VERIFY_TOKEN`). TUDO OPCIONAL: vazio, o botão não aparece e a conexão oficial continua
/// pelo modo avançado — dá para subir o código antes de a Meta aprovar o app.
///
///   • `AppSecret` troca o código pelo token e confere a assinatura do webhook das conexões feitas
///     pelo botão (elas não têm segredo próprio). Trocar o segredo no painel da Meta sem trocar
///     aqui derruba o recebimento de TODAS elas.
///   • `ConfigId` é a configuração do Login do Facebook para empresas, do tipo cadastro incorporado.
///   • `VerifyToken` é o que se cola na URL de retorno do webhook DO APP, uma vez para todos.
/// ===========================================================================================</summary>
public sealed class OpcoesMeta
{
    public string AppId { get; set; } = "";
    public string AppSecret { get; set; } = "";
    public string ConfigId { get; set; } = "";
    public string VerifyToken { get; set; } = "";

    /// <summary>O botão pode aparecer: os três que o fluxo usa estão preenchidos.</summary>
    public bool Disponivel =>
        !string.IsNullOrWhiteSpace(AppId)
        && !string.IsNullOrWhiteSpace(AppSecret)
        && !string.IsNullOrWhiteSpace(ConfigId);

    /// <summary>Alguém começou a preencher e parou: o botão não aparece, e quem subiu acha que
    /// aparece. Vira um aviso no log da subida.</summary>
    public bool PelaMetade =>
        !Disponivel
        && (!string.IsNullOrWhiteSpace(AppId) || !string.IsNullOrWhiteSpace(AppSecret)
            || !string.IsNullOrWhiteSpace(ConfigId) || !string.IsNullOrWhiteSpace(VerifyToken));
}
