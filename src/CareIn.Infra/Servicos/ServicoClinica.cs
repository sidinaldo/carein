using CareIn.Core.Whatsapp;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Implantacao;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace CareIn.Infra.Servicos;

/// <summary>Os dados da PRÓPRIA clínica (o filtro global só deixa ver a do token) e o checklist de
/// primeiros passos. O slug não se edita aqui: é o endereço do portal público, e muda só pelo
/// operador.</summary>
public sealed partial class ServicoClinica(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio) : IServicoClinica
{
    public async Task<DadosClinica> ObterAsync(CancellationToken ct) =>
        Dto(await db.Clinicas.AsNoTracking().FirstOrDefaultAsync(ct) ?? throw new NaoEncontradoException());

    public async Task<DadosClinica> AlterarAsync(AlteracaoClinica a, CancellationToken ct)
    {
        var clinica = await db.Clinicas.FirstOrDefaultAsync(ct) ?? throw new NaoEncontradoException();
        var fuso = a.FusoHorario?.Trim() ?? "";
        if (!HorarioDaClinica.FusoValido(fuso))
            throw new RegraDeNegocioException("Fuso horário desconhecido. Use o nome IANA, como America/Fortaleza.");

        clinica.Nome = Validacao.Nome(a.Nome, "nome da clínica");
        clinica.FusoHorario = fuso;
        clinica.Telefone = TelefoneDaClinica(a.Telefone);
        clinica.EmailContato = string.IsNullOrWhiteSpace(a.EmailContato) ? null : Validacao.Email(a.EmailContato);
        clinica.Endereco = Opcional(a.Endereco, 300, "endereço");
        if (a.AntecedenciaMinimaMinutos is { } antecedencia)
        {
            if (antecedencia < 0 || antecedencia > Clinica.AntecedenciaMaximaMinutos)
                throw new RegraDeNegocioException("A antecedência mínima vai de 0 a 7 dias.");
            clinica.AntecedenciaMinimaMinutos = antecedencia;
        }
        if (a.PortalAtivo is { } ativo) clinica.PortalAtivo = ativo;
        if (a.PortalExigeAprovacao is { } aprovacao) clinica.PortalExigeAprovacao = aprovacao;
        if (a.PortalDiasAFrente is { } dias)
        {
            if (dias < 1 || dias > Clinica.PortalDiasMaximo)
                throw new RegraDeNegocioException($"A agenda online mostra de 1 a {Clinica.PortalDiasMaximo} dias à frente.");
            clinica.PortalDiasAFrente = dias;
        }
        if (a.TravaChamada is { } trava) clinica.TravaChamada = trava;

        ServicoTrilha.Registrar(db, relogio, clinica.Id, contexto.UsuarioId, AcoesTrilha.ClinicaAlterada, $"clinica:{clinica.Slug}");
        await db.SaveChangesAsync(ct);
        return Dto(clinica);
    }

    /// <summary>===================== PRIMEIROS PASSOS: DERIVADOS, NÃO GUARDADOS =====================
    /// Cada passo é uma pergunta ao estado real (padrão do Nexora): o WhatsApp que cai volta a acender
    /// o passo sozinho.
    /// ==============================================================</summary>
    public async Task<OnboardingDto> OnboardingAsync(CancellationToken ct)
    {
        var clinica = await db.Clinicas.AsNoTracking().FirstOrDefaultAsync(ct) ?? throw new NaoEncontradoException();
        var passos = new List<PassoOnboarding>
        {
            new("dados_clinica", "Preencher o telefone de contato da clínica", !string.IsNullOrWhiteSpace(clinica.Telefone)),
            new("equipe", "Convidar a equipe",
                await db.Usuarios.AsNoTracking().AnyAsync(u => u.Papel != PapelUsuario.Dono && u.Ativo, ct)),
            new("whatsapp", "Conectar o WhatsApp da clínica",
                await db.Conexoes.AsNoTracking().AnyAsync(c => c.Status == StatusConexao.Conectado && c.ProblemaConferencia == null, ct)),
            new("profissional", "Cadastrar quem atende",
                await db.Profissionais.AsNoTracking().AnyAsync(p => p.Ativo, ct)),
            new("grade", "Montar a grade de quem atende",
                await db.GradeTurnos.AsNoTracking().AnyAsync(g => db.Profissionais.Any(p => p.Id == g.ProfissionalId && p.Ativo), ct)),
            new("tipo_consulta", "Cadastrar os tipos de consulta",
                await db.TiposConsulta.AsNoTracking().AnyAsync(t => t.Ativo, ct))
        };
        return new OnboardingDto(passos, passos.All(p => p.Feito));
    }

    /// <summary>Telefone de contato: com DDD (fixo ou celular), gravado já formatado "(84) 3222-4455".
    /// 0800/0300/0500 valem como vieram (só dígitos agrupados).</summary>
    private static string? TelefoneDaClinica(string? valor)
    {
        var limpo = valor?.Trim();
        if (string.IsNullOrEmpty(limpo)) return null;
        var digitos = new string(limpo.Where(char.IsDigit).ToArray());
        if (digitos.Length == 11 && (digitos.StartsWith("0800") || digitos.StartsWith("0300") || digitos.StartsWith("0500")))
            return $"{digitos[..4]} {digitos[4..7]} {digitos[7..]}";
        // Mais estrito que o canonicalizador, que aceita qualquer DDI: este é o número que o paciente vai discar.
        var local = digitos.Length > 11 && digitos.StartsWith("55") ? digitos[2..] : digitos;
        if (!TelefoneLocal().IsMatch(local))
            throw new RegraDeNegocioException(
                "Telefone fora do formato. Use DDD + número: fixo com 8 dígitos, como (84) 3222-4455, ou celular com 9 começando em 9, como (84) 98888-7777.");
        return CanonicalizadorTelefone.Formatar(limpo);
    }

    /// <summary>DDD sem zero + fixo de 8 dígitos, ou + celular de 9 que começa com 9.</summary>
    [GeneratedRegex("^[1-9][1-9]([0-9]{8}|9[0-9]{8})$")]
    private static partial Regex TelefoneLocal();

    private static string? Opcional(string? valor, int max, string campo)
    {
        var limpo = valor?.Trim();
        if (string.IsNullOrEmpty(limpo)) return null;
        if (limpo.Length > max) throw new RegraDeNegocioException($"O {campo} passa de {max} caracteres.");
        return limpo;
    }

    private static DadosClinica Dto(Clinica c) =>
        new(c.Id, c.Nome, c.Slug, c.FusoHorario, c.Telefone, c.EmailContato, c.Endereco, c.AntecedenciaMinimaMinutos,
            c.PortalAtivo, c.PortalExigeAprovacao, c.PortalDiasAFrente, c.TravaChamada,
            c.Tipo is { } t ? ModelosDeClinica.Nome(t) : null);
}
