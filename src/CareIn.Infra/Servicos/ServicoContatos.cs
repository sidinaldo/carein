using System.Globalization;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Implantacao;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Infra.Servicos;

/// <summary>===================== IMPORTAR CONTATOS =====================
/// A base que a clínica já tem (planilha, lista colada, agenda do celular) vira cadastro de paciente. A mesma
/// conferência vale antes e na hora de gravar.
///
/// ⚠️ IMPORTAR NÃO ENVIA NADA: aqui só nasce cadastro. O lembrete sai depois, quando houver consulta marcada,
/// e só para quem a regra escolhida autoriza (`Paciente.AutorizacaoLembrete`).
///
/// ⚠️ Tudo ou nada: uma linha incluída com erro e nada é gravado. Quem já está cadastrado fica como está.
///
/// Desfazer apaga só o cadastro que ninguém usou depois: sem consulta, fila, prontuário ou pedido, e sem
/// alteração. O resto fica, e a tela diz quantos e por quê.
/// ==============================================================</summary>
public sealed class ServicoContatos(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, LeitorDeAgenda leitor) : IServicoContatos
{
    public const int MaxContatos = 3000;

    // ==================================================================== ler
    /// <summary>Os títulos que reconhecemos (os do Google Contatos inclusive), sem acento e em minúsculas. A
    /// ordem dos cinco primeiros é a que vale para a lista sem títulos.</summary>
    private static readonly (string Campo, string[] Titulos)[] Colunas =
    [
        ("nome", ["nome", "nome completo", "paciente", "nome do paciente", "cliente", "contato", "name", "full name", "first name", "given name"]),
        ("telefone", ["telefone", "celular", "whatsapp", "fone", "telefone celular", "numero", "telefone 1", "contato telefonico", "phone", "mobile phone", "phone 1 - value"]),
        ("nascimento", ["nascimento", "data de nascimento", "data nascimento", "dt nascimento", "dt. nascimento", "aniversario", "birthday"]),
        ("cpf", ["cpf", "documento"]),
        ("email", ["email", "e-mail", "e-mail 1 - value", "e-mail address"]),
        ("lembrete", ["lembrete", "lembretes", "aceita lembrete", "aceita lembretes", "recebe lembrete", "recebe lembretes", "autoriza", "autoriza lembrete", "autorizacao", "consentimento", "aceita whatsapp"]),
        ("sobrenome", ["sobrenome", "last name", "family name"])
    ];
    private const int ColunasSemTitulo = 5;

    public async Task<ConferenciaDeContatos> LerAsync(string? texto, byte[]? arquivo, string? nomeDoArquivo, string? dddPadrao, CancellationToken ct)
    {
        if (arquivo is null && string.IsNullOrWhiteSpace(texto)) throw new RegraDeNegocioException("Cole a lista ou escolha um arquivo.");
        if (texto?.Length > LeitorDePlanilha.MaxBytes) throw new RegraDeNegocioException("A lista colada é grande demais. Divida em partes.");
        if (arquivo is not null && LeitorDeVcard.Reconhece(arquivo, nomeDoArquivo))
        {
            // A agenda mistura paciente com contato pessoal: nada vem marcado, a pessoa escolhe.
            var daAgenda = LeitorDeVcard.Ler(arquivo, MaxContatos)
                .Select(c => new LinhaContato(c.Nome, string.Join(" / ", c.Telefones), c.Nascimento, null, c.Email, null, Incluir: false)).ToList();
            return await ConferirAsync(daAgenda, dddPadrao, null, [], ct);
        }

        var linhas = arquivo is not null ? LeitorDePlanilha.DoArquivo(arquivo, nomeDoArquivo, MaxContatos) : LeitorDePlanilha.DoTexto(texto!, MaxContatos);
        if (linhas.Count == 0) throw new RegraDeNegocioException("Não há nenhuma linha preenchida.");
        var titulos = linhas[0];
        var campos = titulos.Select(t => (string?)Colunas.FirstOrDefault(c => c.Titulos.Contains(SemAcento(t))).Campo).ToArray();
        var ignoradas = new List<string>();
        if (campos.Contains("nome"))
        {
            linhas.RemoveAt(0);
            // Coluna vazia do começo ao fim (o Google exporta dezenas) não vale um aviso.
            ignoradas.AddRange(titulos.Where((t, i) => campos[i] is null && t.Length > 0 && linhas.Any(l => i < l.Length && l[i].Length > 0)));
            if (linhas.Count == 0) throw new RegraDeNegocioException("A planilha só tem a linha de títulos.");
        }
        else if (campos.Any(c => c is not null))
            throw new RegraDeNegocioException("A planilha tem títulos, mas nenhuma coluna \"Nome\". Escreva Nome no título da coluna com o nome do paciente.");
        else campos = Colunas.Take(ColunasSemTitulo).Select(c => (string?)c.Campo).ToArray();

        string? Celula(string[] l, string campo)
        {
            for (var i = 0; i < campos.Length && i < l.Length; i++) if (campos[i] == campo && l[i].Length > 0) return l[i];
            return null;
        }
        var lidas = linhas.Select(l => new LinhaContato(Vazio($"{Celula(l, "nome")} {Celula(l, "sobrenome")}"), Celula(l, "telefone"),
            Celula(l, "nascimento"), Celula(l, "cpf"), Celula(l, "email"), SimOuNao(Celula(l, "lembrete")))).ToList();
        return await ConferirAsync(lidas, dddPadrao, null, ignoradas, ct);
    }

    /// <summary>O que não se reconhece volta como veio, e a conferência aponta.</summary>
    private static string? SimOuNao(string? celula) => SemAcento(celula ?? "") switch
    {
        "" => null,
        "sim" or "s" or "x" or "ok" or "1" or "yes" or "aceita" or "autorizado" or "autorizada" or "autoriza" or "true" or "verdadeiro" => "sim",
        "nao" or "n" or "0" or "no" or "nao aceita" or "nao autoriza" or "nao autorizado" or "recusou" or "false" or "falso" => "nao",
        _ => celula
    };

    // ==================================================================== conferir
    public Task<ConferenciaDeContatos> ConferirAsync(PedidoDeContatos pedido, CancellationToken ct) =>
        ConferirAsync(Linhas(pedido), pedido.DddPadrao, Regra(pedido, exigir: false), [], ct);

    private static IReadOnlyList<LinhaContato> Linhas(PedidoDeContatos pedido)
    {
        var linhas = pedido.Linhas ?? [];
        if (linhas.Count == 0) throw new RegraDeNegocioException("Informe ao menos um contato.");
        if (linhas.Count > MaxContatos) throw new RegraDeNegocioException($"No máximo {MaxContatos} contatos por vez.");
        return linhas;
    }

    private static RegraDeLembrete? Regra(PedidoDeContatos pedido, bool exigir)
    {
        var regra = TextosContatos.Regra.DoTexto(pedido.Regra);
        if (regra is null && exigir) throw new RegraDeNegocioException("Escolha quem pode receber lembrete.");
        return regra;
    }

    private sealed record Existente(long Id, string Nome, string? Telefone, string? Cpf, DateOnly? Nascimento, bool Ativo);

    private async Task<ConferenciaDeContatos> ConferirAsync(IReadOnlyList<LinhaContato> linhas, string? dddPadrao, RegraDeLembrete? regra,
        IReadOnlyList<string> ignoradas, CancellationToken ct) =>
        (await InterpretarAsync(linhas, dddPadrao, regra, ignoradas, ct)).Conferencia;

    /// <summary>A conferência e, para cada linha nova sem erro, o cadastro que ela vira (ainda fora do banco).</summary>
    private async Task<(ConferenciaDeContatos Conferencia, List<Paciente> Novos)> InterpretarAsync(IReadOnlyList<LinhaContato> linhas,
        string? dddPadrao, RegraDeLembrete? regra, IReadOnlyList<string> ignoradas, CancellationToken ct)
    {
        var ddd = Vazio(dddPadrao);
        if (ddd is not null && !TelefoneDeContato.DddExiste(ddd)) throw new RegraDeNegocioException($"O DDD {ddd} não existe.");
        var pacientes = await db.Pacientes.AsNoTracking()
            .Select(p => new Existente(p.Id, p.Nome, p.Telefone, p.Cpf, p.DataNascimento, p.Ativo)).ToListAsync(ct);
        var porCpf = pacientes.Where(p => p.Cpf is not null).ToDictionary(p => p.Cpf!);
        var porNome = pacientes.ToLookup(p => SemAcento(p.Nome));
        var porTelefone = pacientes.Where(p => p.Telefone is not null).ToLookup(p => p.Telefone!);
        var naoQuerem = (await db.NumerosListaNegra.AsNoTracking().Select(n => n.TelefoneChave).ToListAsync(ct)).ToHashSet();

        var vistos = new Dictionary<string, int>();
        var cpfsVistos = new Dictionary<string, int>();
        var telefonesVistos = new Dictionary<string, (string Nome, int Numero)>();
        var novos = new List<Paciente>();
        var conferidas = new List<ContatoConferido>(linhas.Count);
        for (var i = 0; i < linhas.Count; i++)
        {
            var l = linhas[i];
            var numero = i + 1;
            var erros = new Dictionary<string, string>();
            var avisos = new List<string>();
            // A mesma regra do cadastro um a um: o que ela recusa vira o erro do campo.
            T? Campo<T>(string campo, Func<T> ler)
            {
                try { return ler(); }
                catch (RegraDeNegocioException e) { erros[campo] = e.Message; return default; }
            }

            var nome = string.IsNullOrWhiteSpace(l.Nome) ? null : Campo("nome", () => ServicoPacientes.NomeDoPaciente(l.Nome));
            if (string.IsNullOrWhiteSpace(l.Nome)) erros["nome"] = "Informe o nome.";
            var fone = TelefoneDeContato.Ler(l.Telefone, ddd);
            if (fone.Erro is { } e) erros["telefone"] = e;
            avisos.AddRange(fone.Avisos);
            var cpf = Campo("cpf", () => ServicoPacientes.Cpf(CpfDaPlanilha(l.Cpf)));
            var nascimento = Campo("dataNascimento", () => Nascimento(l.DataNascimento));
            var email = string.IsNullOrWhiteSpace(l.Email) ? null : Campo("email", () => EmailDoContato(l.Email));
            var lembrete = SimOuNao(l.Lembrete);
            if (lembrete is not (null or "sim" or "nao")) erros["lembrete"] = "Escolha Sim, Não ou deixe em branco.";

            var chave = nome is null ? null : SemAcento(nome);
            var situacao = erros.Count > 0 ? "com_erro" : "novo";
            Existente? cadastrado = null;
            if (cpf is not null && porCpf.TryGetValue(cpf, out var doCpf)) cadastrado = doCpf;
            else if (chave is not null && !erros.ContainsKey("telefone"))
                cadastrado = porNome[chave].FirstOrDefault(p => p.Telefone == fone.Celular
                    && (p.Telefone is not null || nascimento is null || p.Nascimento is null || p.Nascimento == nascimento));

            if (cadastrado is not null)
            {
                // Quem já é paciente não muda: um erro nas outras colunas não importa.
                situacao = "ja_cadastrado";
                erros.Clear(); avisos.Clear();
                avisos.Add((SemAcento(cadastrado.Nome) == chave ? "Já é paciente" : $"Já é paciente, como {cadastrado.Nome}")
                           + (cadastrado.Ativo ? ", fica como está." : ", com o cadastro desativado. Reative em Pacientes."));
            }
            else if (l.Incluir && situacao == "novo")
            {
                var identidade = $"{chave}|{fone.Celular ?? "sem:" + nascimento}";
                if (vistos.TryGetValue(identidade, out var igual))
                {
                    situacao = "repetido";
                    avisos.Clear();
                    avisos.Add($"Igual à linha {igual}: entra uma vez só.");
                }
                else if (cpf is not null && !cpfsVistos.TryAdd(cpf, numero))
                {
                    situacao = "com_erro";
                    erros["cpf"] = $"Este CPF já está na linha {cpfsVistos[cpf]}, com outro nome.";
                }
                else vistos[identidade] = numero;
            }

            if (situacao == "novo")
            {
                if (fone.Celular is { } tel)
                {
                    if (porTelefone[tel].FirstOrDefault() is { } outro) avisos.Add($"Mesmo WhatsApp de {outro.Nome}: ficam os dois cadastros.");
                    else if (telefonesVistos.TryGetValue(tel, out var na)) avisos.Add($"Mesmo WhatsApp de {na.Nome}, na linha {na.Numero}: ficam os dois cadastros.");
                    else if (l.Incluir) telefonesVistos[tel] = (nome!, numero);
                }
                else avisos.Add(fone.Fixo is null ? "Sem WhatsApp: entra no cadastro, sem lembrete."
                    : $"{fone.Fixo} é telefone fixo e não recebe WhatsApp: vai para a observação do cadastro.");
                if (porNome[chave!].FirstOrDefault() is { } xara) avisos.Add($"Já existe {xara.Nome} com outro telefone. Confira se é a mesma pessoa.");
            }

            var autorizacao = lembrete == "nao" ? AutorizacaoLembrete.Recusado
                : regra == RegraDeLembrete.Todos || (regra == RegraDeLembrete.Marcados && lembrete == "sim") ? AutorizacaoLembrete.Autorizado
                : AutorizacaoLembrete.SemAutorizacao;
            string? sem = situacao != "novo" ? null
                : fone.Celular is null ? "sem WhatsApp"
                : lembrete == "nao" ? "a lista diz que não aceita"
                : naoQuerem.Contains(fone.Celular) ? "este número pediu para não receber"
                : regra is not null && autorizacao != AutorizacaoLembrete.Autorizado ? "falta autorizar" : null;
            conferidas.Add(new ContatoConferido(numero,
                // Data e CPF voltam como a pessoa lê (o Excel manda 29221); o telefone, como veio, para o DDD poder mudar.
                l with { Lembrete = lembrete, Cpf = cpf ?? l.Cpf, DataNascimento = nascimento?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? l.DataNascimento },
                situacao,
                fone.Celular is { } c ? CanonicalizadorTelefone.Formatar(c) : fone.Fixo, erros, avisos,
                situacao != "novo" ? null : sem is not null ? false : regra is null ? null : true, sem));

            if (situacao == "novo" && l.Incluir)
                novos.Add(new Paciente
                {
                    Nome = nome!, Telefone = fone.Celular, Cpf = cpf, DataNascimento = nascimento, Email = email,
                    Observacao = fone.Celular is null && fone.Fixo is not null ? $"Telefone fixo: {fone.Fixo}" : null, AutorizacaoLembrete = autorizacao
                });
        }

        var incluidas = conferidas.Where(c => c.Linha.Incluir).ToList();
        int Quantas(string s) => incluidas.Count(c => c.Situacao == s);
        return (new ConferenciaDeContatos(conferidas, Quantas("novo"), Quantas("ja_cadastrado"), Quantas("repetido"), Quantas("com_erro"),
            incluidas.Count(c => c.RecebeLembrete == true), incluidas.Count(c => c.RecebeLembrete == false), ignoradas), novos);
    }

    // ==================================================================== gravar
    public async Task<ContatosImportados> ImportarAsync(PedidoDeContatos pedido, CancellationToken ct)
    {
        var linhas = Linhas(pedido);
        var origem = TextosContatos.Origem.DoTexto(pedido.Origem) ?? throw new RegraDeNegocioException("Escolha de onde vêm estes contatos.");
        var detalhe = Vazio(pedido.OrigemDetalhe);
        if (origem == OrigemContatos.Outra && detalhe is null) throw new RegraDeNegocioException("Escreva de onde vêm estes contatos.");
        if (detalhe?.Length > ImportacaoContatos.MaxDetalhe) throw new RegraDeNegocioException($"A origem passa de {ImportacaoContatos.MaxDetalhe} caracteres.");
        var regra = Regra(pedido, exigir: true)!.Value;
        if (regra == RegraDeLembrete.Todos && !TextosContatos.AceitaTodos(origem))
            throw new RegraDeNegocioException("Contato de outra origem só recebe lembrete com o Sim de cada pessoa. Escolha outra regra.");
        if (!pedido.Confirmo) throw new RegraDeNegocioException("Confirme que a clínica pode guardar estes contatos.");
        var fonte = Vazio(pedido.Fonte) ?? "Lista";
        if (fonte.Length > ImportacaoContatos.MaxFonte) fonte = fonte[..ImportacaoContatos.MaxFonte];

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Dois cliques ou duas pessoas ao mesmo tempo: a segunda confere depois que a primeira gravou.
            await TravarAsync(ct);
            var (c, novos) = await InterpretarAsync(linhas, pedido.DddPadrao, regra, [], ct);
            if (c.ComErro > 0)
                throw new RegraDeNegocioException(c.ComErro == 1 ? "Há 1 contato para corrigir. Nada foi gravado." : $"Há {c.ComErro} contatos para corrigir. Nada foi gravado.");
            if (novos.Count == 0) return new ContatosImportados(null, 0, c.JaCadastrados, c.Repetidos, 0);

            var agora = Agora;
            var importacao = new ImportacaoContatos
            {
                Origem = origem, OrigemDetalhe = detalhe, Fonte = fonte, Regra = regra, Criados = novos.Count, CriadoPor = contexto.UsuarioId, CriadoEm = agora
            };
            db.ImportacoesContatos.Add(importacao);
            await db.SaveChangesAsync(ct);
            foreach (var p in novos)
            {
                p.ImportacaoId = importacao.Id;
                p.CriadoEm = p.AtualizadoEm = agora;
            }
            db.Pacientes.AddRange(novos);
            Trilha(AcoesTrilha.ContatosImportados, $"importacao:{importacao.Id}:{novos.Count}");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new ContatosImportados(importacao.Id, novos.Count, c.JaCadastrados, c.Repetidos, c.Recebem);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new RegraDeNegocioException("Os cadastros mudaram agora há pouco. Confira a lista de novo. Nada foi gravado.", conflito: true);
        }
    }

    // ==================================================================== desfazer
    public async Task<EfeitoDeDesfazer> EfeitoAsync(long id, CancellationToken ct)
    {
        await AbertaAsync(id, ct);
        return await EfeitoDeAsync(id, ct);
    }

    public async Task<EfeitoDeDesfazer> DesfazerAsync(long id, CancellationToken ct)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await TravarAsync(ct);
            var importacao = await AbertaAsync(id, ct);
            var efeito = await EfeitoDeAsync(id, ct);
            if (efeito.Apagar == 0) throw new RegraDeNegocioException("Não há o que desfazer: todos os cadastros desta importação já estão em uso.", conflito: true);
            // A condição vai no próprio DELETE: quem ganhou consulta neste instante fica.
            var apagados = await SemUso(id).ExecuteDeleteAsync(ct);
            importacao.DesfeitaEm = Agora;
            importacao.DesfeitaPor = contexto.UsuarioId;
            importacao.Apagados = apagados;
            Trilha(AcoesTrilha.ImportacaoDesfeita, $"importacao:{id}:{apagados}");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return efeito with { Apagar = apagados, Manter = efeito.Apagar + efeito.Manter - apagados };
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            throw new RegraDeNegocioException("Um destes pacientes acabou de ser usado. Nada foi desfeito; tente de novo.", conflito: true);
        }
    }

    private async Task<ImportacaoContatos> AbertaAsync(long id, CancellationToken ct)
    {
        var i = await db.ImportacoesContatos.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException("Importação não encontrada.");
        return i.DesfeitaEm is null ? i : throw new RegraDeNegocioException("Esta importação já foi desfeita.", conflito: true);
    }

    private IQueryable<Paciente> EmUso(long importacaoId) => db.Pacientes.Where(p => p.ImportacaoId == importacaoId
        && (db.Consultas.Any(c => c.PacienteId == p.Id) || db.ListaEspera.Any(e => e.PacienteId == p.Id)
            || db.RegistrosClinicos.Any(r => r.PacienteId == p.Id) || db.DocumentosClinicos.Any(d => d.PacienteId == p.Id)
            || db.SolicitacoesTitular.Any(s => s.PacienteId == p.Id)));

    private IQueryable<Paciente> SemUso(long importacaoId) => SemUso(db, db.Pacientes.Where(p => p.ImportacaoId == importacaoId));

    /// <summary>Destes cadastros, os que ninguém usou nem alterou depois de criados: podem ser apagados.</summary>
    internal static IQueryable<Paciente> SemUso(CareInDbContext db, IQueryable<Paciente> de) => de.Where(p => p.AtualizadoEm == p.CriadoEm
        && !db.Consultas.Any(c => c.PacienteId == p.Id) && !db.ListaEspera.Any(e => e.PacienteId == p.Id)
        && !db.RegistrosClinicos.Any(r => r.PacienteId == p.Id) && !db.DocumentosClinicos.Any(d => d.PacienteId == p.Id)
        && !db.SolicitacoesTitular.Any(s => s.PacienteId == p.Id));

    private async Task<EfeitoDeDesfazer> EfeitoDeAsync(long id, CancellationToken ct)
    {
        var total = await db.Pacientes.CountAsync(p => p.ImportacaoId == id, ct);
        var apagar = await SemUso(id).CountAsync(ct);
        var emUso = await EmUso(id).CountAsync(ct);
        var alterados = total - apagar - emUso;
        var motivos = new List<string>();
        if (emUso > 0) motivos.Add(emUso == 1 ? "1 já tem consulta, lista de espera, prontuário ou pedido de privacidade" : $"{emUso} já têm consulta, lista de espera, prontuário ou pedido de privacidade");
        if (alterados > 0) motivos.Add(alterados == 1 ? "1 teve o cadastro alterado depois" : $"{alterados} tiveram o cadastro alterado depois");
        return new EfeitoDeDesfazer(apagar, total - apagar, motivos);
    }

    // ==================================================================== a tela
    public async Task<TelaDeContatos> TelaAsync(CancellationToken ct)
    {
        var fuso = await leitor.FusoAsync(ct);
        var ddd = await DddSugeridoAsync(db, ct);
        var feitas = await (
                from i in db.ImportacoesContatos
                join u in db.Usuarios on i.CriadoPor equals u.Id
                from d in db.Usuarios.Where(d => d.Id == i.DesfeitaPor).DefaultIfEmpty()
                orderby i.Id descending
                select new { i, Por = u.Nome, DesfeitaPor = d == null ? null : d.Nome })
            .AsNoTracking().Take(50).ToListAsync(ct);
        return new TelaDeContatos(ddd, MaxContatos,
            Enum.GetValues<OrigemContatos>().Select(o => new OpcaoDeOrigem(TextosContatos.Origem.Texto(o), TextosContatos.NomeDaOrigem(o), TextosContatos.AceitaTodos(o))).ToList(),
            feitas.Select(x => new ImportacaoFeita(x.i.Id, Local(x.i.CriadoEm, fuso), x.Por, NomeDaOrigem(x.i), x.i.Fonte, TextosContatos.NomeDaRegra(x.i.Regra), x.i.Criados,
                x.i.DesfeitaEm is { } em ? Local(em, fuso) : null, x.DesfeitaPor, x.i.Apagados)).ToList());
    }

    // ==================================================================== apoio
    internal static async Task<string?> DddSugeridoAsync(CareInDbContext db, CancellationToken ct)
    {
        var telefone = new string((await db.Clinicas.AsNoTracking().Select(c => c.Telefone).FirstAsync(ct) ?? "").Where(char.IsAsciiDigit).ToArray());
        if (telefone.Length is 12 or 13 && telefone.StartsWith("55", StringComparison.Ordinal)) telefone = telefone[2..];
        return telefone.Length is 10 or 11 && TelefoneDeContato.DddExiste(telefone[..2]) ? telefone[..2]
            // Sem telefone na clínica, o DDD mais comum entre os pacientes.
            : await db.Pacientes.Where(p => p.Telefone != null && p.Telefone.Length == 13 && p.Telefone.StartsWith("55"))
                .GroupBy(p => p.Telefone!.Substring(2, 2)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key).FirstOrDefaultAsync(ct);
    }

    internal static string NomeDaOrigem(ImportacaoContatos i) =>
        TextosContatos.NomeDaOrigem(i.Origem) + (i.OrigemDetalhe is { } d ? $": {d}" : "");

    private Task TravarAsync(CancellationToken ct) => TravarAsync(db, contexto.ClinicaId, ct);
    /// <summary>Uma importação por vez na clínica, de contatos ou de agenda: as duas criam paciente.</summary>
    internal static Task TravarAsync(CareInDbContext db, long clinicaId, CancellationToken ct) => db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(7303, {(int)clinicaId})", ct);
    private void Trilha(string acao, string alvo) => ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, acao, alvo);
    private DateTime Agora => relogio.GetUtcNow().UtcDateTime;

    /// <summary>O Excel guarda CPF como número e come os zeros da frente.</summary>
    private static string? CpfDaPlanilha(string? cpf) =>
        cpf?.Trim() is { Length: >= 9 and < 11 } c && c.All(char.IsAsciiDigit) ? c.PadLeft(11, '0') : cpf;

    private static string EmailDoContato(string email)
    {
        const string incompleto = "Este e-mail não está completo. Ex.: maria@email.com.";
        try { var e = Validacao.Email(email); return e.LastIndexOf('.') > e.IndexOf('@') ? e : throw new RegraDeNegocioException(incompleto); }
        catch (RegraDeNegocioException) { throw new RegraDeNegocioException(incompleto); }
    }

    private static readonly string[] FormatosDeData = ["d/M/yyyy", "yyyy-M-d", "d-M-yyyy", "d.M.yyyy", "yyyyMMdd"];

    /// <summary>31/12/1980, 31/12/80, 1980-12-31 (com ou sem hora) ou o número que o Excel usa para data.</summary>
    private DateOnly? Nascimento(string? texto)
    {
        var t = Vazio(texto)?.Split(' ', 'T')[0];
        if (t is null) return null;
        var hoje = DateOnly.FromDateTime(Agora);
        DateOnly d;
        if (t.Length <= 5 && int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var serie) && serie > 366)
            d = new DateOnly(1899, 12, 30).AddDays(serie);
        else if (DateOnly.TryParseExact(t, "d/M/yy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var curta))
        {
            // Com dois dígitos, o ano é o mais recente que já passou: 80 é 1980, 05 é 2005.
            d = curta;
            while (d > hoje) d = d.AddYears(-100);
            if (d.Year < 1930 && d.AddYears(100) <= hoje) d = d.AddYears(100);
        }
        else if (!DateOnly.TryParseExact(t, FormatosDeData, CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
            throw new RegraDeNegocioException("Data de nascimento inválida. Ex.: 31/12/1980.");
        return d <= hoje && d.Year >= 1900 ? d : throw new RegraDeNegocioException("Data de nascimento fora do possível.");
    }

    private static string? Vazio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Local(DateTime utc, string fuso) => HorarioDaClinica.ParaLocal(utc, fuso).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);

    private static string SemAcento(string s) => TextoSemAcento.De(s);
}
