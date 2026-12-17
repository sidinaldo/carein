using CareIn.Core.Entidades;
using CareIn.Core.Planos;
using CareIn.Infra.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Whatsapp;

/// <summary>===================== COMO A AUTOMÁTICA SAI =====================
///
/// RODA SEM TENANT, nos motores: tudo por `IgnoreQueryFilters`, recortado pela clínica do pedido.
/// Copiada do Nexora; quem escolhe o template de cada automação clínica (lembrete, confirmação) é a
/// Fase 3, e chega aqui pronto no pedido.
///
/// A ordem das perguntas:
///   ·  a clínica está bloqueada pelo operador? → não sai;
///   ·  o plano está fora da vigência (piloto vencido, inadimplente)? → não sai;
///   0. o paciente pediu para não receber automática (`NumeroListaNegra`)? → não sai;
///   1. o número oficial está liberado para a clínica? → senão, não sai (ver `OficialForaDoPlano`);
///   2. a janela permite texto livre? (Evolution sempre; API oficial só nas 24h) → texto livre;
///   3. há template escolhido para ESTA automação? → senão, não sai;
///   4. ele está aprovado, e é da conta (WABA) do número por onde a mensagem sai? → senão, não sai;
///   5. sai o template, preenchido para este paciente.
/// ===============================================================================</summary>
public class SaidaDaAutomatica(
    CareInDbContext db, TimeProvider relogio, IDireitoWhatsappOficial direitos) : ISaidaDaAutomatica
{
    public const string ClinicaBloqueada =
        "A clínica está bloqueada no CareIn: nenhuma mensagem automática sai até o desbloqueio.";

    public const string PediuParaNaoReceber =
        "O paciente pediu para não receber mensagens automáticas neste número.";

    public async Task<SaidaAutomatica> DecidirAsync(PedidoAutomatico pedido, CancellationToken ct)
    {
        // Clínica bloqueada pelo operador: nada automático sai (a linha fica, com o motivo).
        var ativa = await db.Clinicas.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(c => c.Id == pedido.ClinicaId && c.Ativa, ct);
        if (!ativa) return SaidaAutomatica.NaoSai(ClinicaBloqueada);

        // Plano vencido (piloto terminado ou inadimplente): o automático para; o resto continua.
        var (assinatura, _) = await LeituraDoPlano.DaClinicaAsync(db, pedido.ClinicaId, ct);
        if (!VigenciaDoPlano.EnviaAutomatico(VigenciaDoPlano.Estado(assinatura, relogio.GetUtcNow().UtcDateTime)))
            return SaidaAutomatica.NaoSai(VigenciaDoPlano.SemEnvioAutomatico);

        // O opt-out vale nos DOIS canais, e pela chave do número (com ou sem o nono dígito).
        var chave = CanonicalizadorTelefone.Chave(pedido.Telefone);
        var optOut = await db.NumerosListaNegra.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(n => n.ClinicaId == pedido.ClinicaId && n.TelefoneChave == chave, ct);
        if (optOut) return SaidaAutomatica.NaoSai(PediuParaNaoReceber);

        var conexao = await db.Conexoes.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Id == pedido.ConexaoId && c.ClinicaId == pedido.ClinicaId)
            .Select(c => new { c.Canal, c.WabaId })
            .FirstOrDefaultAsync(ct);
        if (conexao == null) return SaidaAutomatica.NaoSai("O número de WhatsApp desta conversa não existe mais.");

        // Na Evolution não há janela que barre: texto livre, sem ler mais nada.
        if (conexao.Canal != CanalWhatsapp.CloudApi) return SaidaAutomatica.TextoLivre;

        // Fora do plano, o número oficial só recebe: nem com a janela aberta a automática sai.
        var liberado = await direitos.LiberadoAsync(pedido.ClinicaId, ct);
        if (OficialForaDoPlano.Bloqueia(conexao.Canal, liberado))
            return SaidaAutomatica.NaoSai(OficialForaDoPlano.Motivo);

        var agora = relogio.GetUtcNow().UtcDateTime;
        if (Janela24h.PermiteTextoLivre(conexao.Canal, pedido.UltimaEntradaEm, agora)) return SaidaAutomatica.TextoLivre;

        const string Fechou = "A janela de 24h do WhatsApp fechou";
        if (pedido.ModeloId == null)
            return SaidaAutomatica.NaoSai($"{Fechou} e não há template escolhido para {pedido.Finalidade}.");

        var modelo = await db.ModelosMensagem.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == pedido.ModeloId && m.ClinicaId == pedido.ClinicaId, ct);
        if (modelo == null || modelo.Status != StatusModelo.Aprovado)
            return SaidaAutomatica.NaoSai(
                $"{Fechou} e o template escolhido para {pedido.Finalidade} não está aprovado pela Meta.");
        if (modelo.WabaId != conexao.WabaId)
            return SaidaAutomatica.NaoSai(
                $"{Fechou} e o template escolhido para {pedido.Finalidade} é de outra conta da Meta: não sai por este número.");

        // Template só sai inteiro (decisão do Muse): sem o dado de uma variável, não sai, e o motivo
        // fica na conversa — nunca uma mensagem com buraco.
        if (PreenchedorModelo.Faltando(modelo.Variaveis, pedido.Dados) is { Count: > 0 } faltam)
            return SaidaAutomatica.NaoSai(
                $"O template escolhido para {pedido.Finalidade} usa {string.Join(" e ", faltam.Select(v => "{{" + v + "}}"))}, "
              + "e este envio não tem esse dado.");

        return SaidaAutomatica.PorModelo(
            new ModeloParaEnvio(modelo.Nome, modelo.Idioma, PreenchedorModelo.Valores(modelo.Variaveis, pedido.Dados)),
            modelo.Id,
            PreenchedorModelo.Preencher(modelo.Corpo, pedido.Dados));
    }
}
