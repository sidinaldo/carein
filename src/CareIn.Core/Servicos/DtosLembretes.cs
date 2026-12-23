using CareIn.Core.Whatsapp;

namespace CareIn.Core.Servicos;

// ===================== LEMBRETES (FASE 3, BLOCO 2) =====================

/// <summary>`Situacao`: a mesma da tela Conexão, para a opção não dizer outra coisa.</summary>
public sealed record ConexaoParaLembrete(long Id, string Nome, string Canal, bool Conectada, SituacaoNumeroDto? Situacao = null);
/// <summary>`Situacao` e `Tom`: o selo do modelo, igual ao da tela Modelos.</summary>
public sealed record ModeloParaLembrete(long Id, long ConexaoId, string Nome, string Status, string Corpo,
    string? Situacao = null, string? Tom = null, string? Titulo = null);

/// <summary>A configuração e o que falta para ela funcionar (`Avisos`): o servidor diz, a tela mostra.
/// Janela em "HH:mm", hora local da clínica.</summary>
public sealed record ConfiguracaoLembretesDto(bool Ativo, bool VesperaAtivo, bool DuasHorasAtivo, long? ConexaoId,
    long? ModeloVesperaId, long? ModeloDuasHorasId, string JanelaInicio, string JanelaFim,
    IReadOnlyList<ConexaoParaLembrete> Conexoes, IReadOnlyList<ModeloParaLembrete> Modelos, IReadOnlyList<string> Avisos,
    SituacaoEnvioDto? Situacao = null);

public sealed record AlteracaoLembretes(bool Ativo, bool VesperaAtivo, bool DuasHorasAtivo, long? ConexaoId,
    long? ModeloVesperaId, long? ModeloDuasHorasId, string JanelaInicio, string JanelaFim);

/// <summary>Um lembrete da consulta, para o painel: quando, como ficou e por quê.</summary>
public sealed record LembreteDto(string Tipo, string AgendadoPara, string Estado, string? Motivo, int Tentativas);
