namespace CareIn.Core.Servicos;

// ===================== LEMBRETES (FASE 3, BLOCO 2) =====================

public sealed record ConexaoParaLembrete(long Id, string Nome, string Canal, bool Conectada);
public sealed record ModeloParaLembrete(long Id, long ConexaoId, string Nome, string Status, string Corpo);

/// <summary>A configuração e o que falta para ela funcionar (`Avisos`): o servidor diz, a tela mostra.
/// Janela em "HH:mm", hora local da clínica.</summary>
public sealed record ConfiguracaoLembretesDto(bool Ativo, bool VesperaAtivo, bool DuasHorasAtivo, long? ConexaoId,
    long? ModeloVesperaId, long? ModeloDuasHorasId, string JanelaInicio, string JanelaFim,
    IReadOnlyList<ConexaoParaLembrete> Conexoes, IReadOnlyList<ModeloParaLembrete> Modelos, IReadOnlyList<string> Avisos);

public sealed record AlteracaoLembretes(bool Ativo, bool VesperaAtivo, bool DuasHorasAtivo, long? ConexaoId,
    long? ModeloVesperaId, long? ModeloDuasHorasId, string JanelaInicio, string JanelaFim);

/// <summary>Um lembrete da consulta, para o painel: quando, como ficou e por quê.</summary>
public sealed record LembreteDto(string Tipo, string AgendadoPara, string Estado, string? Motivo, int Tentativas);
