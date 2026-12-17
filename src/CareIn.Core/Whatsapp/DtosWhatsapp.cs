namespace CareIn.Core.Whatsapp;

/// <summary>A situação do número oficial na Meta, pronta para a tela (ver `SituacaoNaMeta.ParaTela`).
/// Os tons são os de `SituacaoNaMeta`: ok, atencao, perigo, neutro.</summary>
public sealed record SituacaoMetaDto(
    string Qualidade, string TomQualidade, string Limite,
    string Conta, string TomConta, string? Motivo, DateTime? AtualizadaEm, string? Alerta);
