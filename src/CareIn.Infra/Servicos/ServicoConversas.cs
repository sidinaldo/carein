using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== A CAIXA DE CONVERSAS DA RECEPÇÃO =====================
///
/// Roda DENTRO de requisição autenticada: o filtro global recorta a clínica, e conversa de outra
/// clínica não é achada (404, igual à inexistente).
///
/// Fase 1, sem a regra do CRM do Nexora: a mensagem recebida vira conversa do paciente e fica aqui.
/// Sem responsável, funil ou "resolver" — o elo com o paciente é da Fase 2.
///
/// A REGRA DE ENVIO É DAQUI, não da tela (`EnvioDaConversaDto`):
///   • QR Code (Evolution): texto livre a qualquer hora;
///   • oficial fora do plano: não envia nada (409 antes de gravar — `OficialForaDoPlano`);
///   • oficial liberado: texto livre só com a janela de 24h aberta; fora dela, template aprovado
///     da conta (WABA) do número.
/// Todo envio passa pelo `EnviadorMensagem` (grava → envia → confirma).
/// ==================================================================================</summary>
public class ServicoConversas(
    CareInDbContext db,
    IContextoClinica contexto,
    TimeProvider relogio,
    IDireitoWhatsappOficial direitos,
    EnviadorMensagem enviador,
    IAvisosAoVivo avisos,
    LeitorDeAgenda leitor,
    IArmazenamentoMidia armazenamento,
    Midia.OpcoesMidia opcoesMidia) : IServicoConversas
{
    public const int TamanhoPagina = 30;
    public const int MensagensPorVez = 50;
    public const int TetoTexto = 4096;

    public const string JanelaFechada =
        "A janela de 24h do WhatsApp fechou: o paciente não escreve há mais de 24 horas. Pela API oficial, "
      + "só sai um template aprovado pela Meta até ele escrever de novo.";

    public const string AnexoForaDaJanela =
        "A janela de 24h do WhatsApp fechou: pela API oficial não sai anexo até o paciente escrever de novo. "
      + "Mande um template aprovado e espere a resposta.";

    public const string ModeloComHorario =
        "Este template usa {{data}} ou {{hora}} da consulta, que a conversa ainda não tem. Ele sai pelas "
      + "automações da agenda.";

    // ==================================================================== listar
    public async Task<PaginaConversasDto> ListarAsync(int pagina, string? busca, CancellationToken ct)
    {
        if (pagina < 1) pagina = 1;

        var conversas = db.Conversas.AsNoTracking();
        var termo = busca?.Trim() ?? "";
        if (termo.Length > 0)
        {
            var digitos = new string(termo.Where(char.IsAsciiDigit).ToArray());
            if (digitos.Length >= 4 && digitos.Length * 2 >= termo.Count(c => !char.IsWhiteSpace(c)))
            {
                // Pedaço do número, ou o número inteiro com/sem o nono dígito.
                var chave = CanonicalizadorTelefone.EhValido(digitos) ? CanonicalizadorTelefone.Chave(digitos) : null;
                conversas = conversas.Where(c => c.Telefone.Contains(digitos) || c.TelefoneChave.Contains(digitos) || c.TelefoneChave == chave);
            }
            else
            {
                // O nome do perfil do WhatsApp ou o de um paciente com este número (o elo é a chave do telefone).
                var padrao = "%" + termo.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
                conversas = conversas.Where(c =>
                    (c.NomePerfil != null && EF.Functions.ILike(EF.Functions.Unaccent(c.NomePerfil), EF.Functions.Unaccent(padrao)))
                    || db.Pacientes.Any(p => p.Ativo && p.Telefone == c.TelefoneChave
                        && EF.Functions.ILike(EF.Functions.Unaccent(p.Nome), EF.Functions.Unaccent(padrao))));
            }
        }

        var linhas = await Resumos(conversas)
            .OrderByDescending(c => c.UltimaMensagemEm).ThenByDescending(c => c.Id)
            .Skip((pagina - 1) * TamanhoPagina)
            .Take(TamanhoPagina + 1)
            .ToListAsync(ct);

        var temMais = linhas.Count > TamanhoPagina;
        var pagina_ = linhas.Take(TamanhoPagina).ToList();
        var pacientes = await PacientesAsync(pagina_.Select(c => c.TelefoneChave), ct);
        var esperando = db.Conversas.AsNoTracking().Where(c => c.AguardandoDesde != null);
        var aguardando = await esperando.CountAsync(ct);
        var maisAntiga = aguardando == 0 ? (long?)null : await esperando
            .OrderBy(c => c.AguardandoDesde).ThenBy(c => c.Id).Select(c => (long?)c.Id).FirstAsync(ct);
        return new PaginaConversasDto(pagina_.Select(c => Dto(c) with { Pacientes = Deles(pacientes, c) }).ToList(), pagina, temMais,
            aguardando, maisAntiga);
    }

    /// <summary>O ELO conversa↔paciente: a mesma chave de telefone (`CanonicalizadorTelefone.Chave`)
    /// dos dois lados. Sem coluna a mais para ficar fora de sincronia — cadastrou o paciente com o
    /// número, a conversa já é dele.</summary>
    private async Task<ILookup<string, PacienteDaConversa>> PacientesAsync(IEnumerable<string> chaves, CancellationToken ct)
    {
        var lista = chaves.Distinct().ToList();
        var pacientes = await db.Pacientes.AsNoTracking().Where(p => p.Ativo && p.Telefone != null && lista.Contains(p.Telefone))
            .OrderBy(p => p.Nome).Select(p => new { p.Telefone, p.Id, p.Nome }).ToListAsync(ct);
        return pacientes.ToLookup(p => p.Telefone!, p => new PacienteDaConversa(p.Id, p.Nome));
    }

    private static List<PacienteDaConversa> Deles(ILookup<string, PacienteDaConversa> pacientes, LinhaResumo c) =>
        pacientes[c.TelefoneChave].ToList();

    /// <summary>Com inicializador, e não construtor: o EF só traduz ordenação por membro atribuído.</summary>
    private sealed class LinhaResumo
    {
        public long Id { get; init; }
        public long ConexaoId { get; init; }
        public string ConexaoNome { get; init; } = null!;
        public CanalWhatsapp Canal { get; init; }
        public string Telefone { get; init; } = null!;
        public string? NomePerfil { get; init; }
        public DateTime UltimaMensagemEm { get; init; }
        public DirecaoMensagem? Direcao { get; init; }
        public string? Previa { get; init; }
        public int NaoLidas { get; init; }
        public DateTime? AguardandoDesde { get; init; }
        public bool OptOut { get; init; }
        public DateTime? UltimaEntradaEm { get; init; }
        public string? WabaId { get; init; }
        public string InstanceName { get; init; } = null!;
        public string? WaId { get; init; }
        public string TelefoneChave { get; init; } = null!;
    }

    private IQueryable<LinhaResumo> Resumos(IQueryable<Conversa> conversas) =>
        from c in conversas
        join x in db.Conexoes on c.ConexaoId equals x.Id
        select new LinhaResumo
        {
            Id = c.Id, ConexaoId = c.ConexaoId, ConexaoNome = x.Nome, Canal = x.Canal, Telefone = c.Telefone,
            NomePerfil = c.NomePerfil, UltimaMensagemEm = c.UltimaMensagemEm, Direcao = c.UltimaMensagemDirecao,
            Previa = c.UltimaMensagemPrevia, NaoLidas = c.NaoLidas, AguardandoDesde = c.AguardandoDesde,
            OptOut = db.NumerosListaNegra.Any(n => n.TelefoneChave == c.TelefoneChave),
            UltimaEntradaEm = c.UltimaEntradaEm, WabaId = x.WabaId, InstanceName = x.InstanceName, WaId = c.WaId,
            TelefoneChave = c.TelefoneChave
        };

    private static ConversaResumoDto Dto(LinhaResumo c) => new(
        c.Id, c.ConexaoId, c.ConexaoNome, c.Canal.ParaApi(), c.Telefone, CanonicalizadorTelefone.Formatar(c.Telefone),
        c.NomePerfil, c.UltimaMensagemEm,
        c.Direcao is { } d ? TextosWhatsapp.Direcao.Texto(d) : null,
        c.Previa, c.NaoLidas, c.AguardandoDesde, c.OptOut);

    // ==================================================================== abrir
    public async Task<ConversaDto> ObterAsync(long id, long? antes, CancellationToken ct)
    {
        var c = await ConversaAsync(id, ct);
        var envio = await EnvioAsync(c, ct);

        var consulta = db.Mensagens.AsNoTracking().Where(m => m.ConversaId == id);
        if (antes is { } corte)
        {
            var ref_ = await db.Mensagens.AsNoTracking()
                .Where(m => m.Id == corte && m.ConversaId == id)
                .Select(m => new { m.CriadoEm, m.Id })
                .FirstOrDefaultAsync(ct) ?? throw new NaoEncontradoException("Mensagem não encontrada.");
            consulta = consulta.Where(m => m.CriadoEm < ref_.CriadoEm || (m.CriadoEm == ref_.CriadoEm && m.Id < ref_.Id));
        }

        var linhas = await consulta
            .OrderByDescending(m => m.CriadoEm).ThenByDescending(m => m.Id)
            .Take(MensagensPorVez + 1)
            .Select(m => new
            {
                m.Id, m.Direcao, m.Texto, m.CriadoEm, m.Ack, m.Erro, m.EnvioIniciadoEm, m.EnviadaEm,
                m.DescartadaEm, m.Origem, m.Historico, m.EditadaEm, m.TipoMidia, m.MidiaNome, m.MidiaMime,
                Autor = db.Usuarios.Where(u => u.Id == m.EnviadaPor).Select(u => u.Nome).FirstOrDefault(),
                Modelo = db.ModelosMensagem.Where(t => t.Id == m.ModeloId).Select(t => t.Nome).FirstOrDefault(),
                Arquivo = db.Midias.Where(a => a.MensagemId == m.Id)
                    .Select(a => new { a.Estado, a.Mime, a.TamanhoBytes, a.Erro, a.ExpiraEm })
                    .FirstOrDefault()
            })
            .ToListAsync(ct);

        var temAnteriores = linhas.Count > MensagensPorVez;
        var mensagens = linhas.Take(MensagensPorVez)
            .Reverse()
            .Select(m => new MensagemDto(
                m.Id, TextosWhatsapp.Direcao.Texto(m.Direcao), m.Texto, m.CriadoEm,
                SituacaoMensagem.De(m.Direcao, m.Ack, m.Erro, m.EnvioIniciadoEm, m.EnviadaEm, m.DescartadaEm),
                m.Erro,
                m.Origem is { } o ? TextosWhatsapp.Origem.Texto(o) : null,
                m.Autor, m.Modelo,
                m.TipoMidia == TipoMidia.Nenhum ? null : new MidiaDto(
                    TextosWhatsapp.TipoMidia.Texto(m.TipoMidia), m.MidiaNome,
                    m.Arquivo == null ? "anunciada" : TextosWhatsapp.EstadoMidia.Texto(m.Arquivo.Estado),
                    m.Arquivo?.Mime ?? ValidadorMidia.Normalizar(m.MidiaMime),
                    m.Arquivo?.TamanhoBytes,
                    m.Arquivo == null ? "Anexo do histórico, de antes do CareIn: o arquivo não foi baixado."
                        : m.Arquivo.Estado == EstadoMidia.Apagada ? "O arquivo saiu do CareIn pelo prazo de retenção."
                        : m.Arquivo.Erro,
                    m.Arquivo?.ExpiraEm,
                    m.Arquivo?.Estado == EstadoMidia.Baixada),
                m.Historico, m.EditadaEm))
            .ToList();

        var pacientes = Deles(await PacientesAsync([c.TelefoneChave], ct), c);
        return new ConversaDto(Dto(c) with { Pacientes = pacientes }, envio, mensagens, temAnteriores,
            await AgendaAsync(pacientes, ct));
    }

    /// <summary>Os estados de uma consulta que ainda vai acontecer (ou está acontecendo).</summary>
    private static readonly EstadoConsulta[] EmAberto =
    [
        EstadoConsulta.Solicitada, EstadoConsulta.Agendada, EstadoConsulta.Confirmada,
        EstadoConsulta.Aguardando, EstadoConsulta.EmAtendimento
    ];

    /// <summary>A próxima consulta de cada paciente do número, com as ações já decididas. Quem não vê a
    /// agenda não recebe nada (nulo); sem paciente cadastrado, lista vazia.</summary>
    private async Task<IReadOnlyList<AgendaNaConversaDto>?> AgendaAsync(List<PacienteDaConversa> pacientes, CancellationToken ct)
    {
        if (!contexto.Pode(Permissao.VerAgenda)) return null;
        if (pacientes.Count == 0) return [];
        var agenda = contexto.Pode(Permissao.Agendar);
        var agora = relogio.GetUtcNow().UtcDateTime;
        var fuso = await leitor.FusoAsync(ct);
        var ids = pacientes.Select(p => p.Id).ToList();

        var consultas = await db.Consultas.AsNoTracking()
            .Where(x => ids.Contains(x.PacienteId) && x.Fim > agora && EmAberto.Contains(x.Estado))
            .Join(db.Profissionais, x => x.ProfissionalId, p => p.Id,
                (x, p) => new { x.Id, x.PacienteId, x.Inicio, x.Fim, x.Estado, x.Encaixe, Prof = p.Nome })
            .OrderBy(x => x.Inicio).ThenBy(x => x.Id)
            .ToListAsync(ct);
        var naLista = agenda
            ? await db.ListaEspera.AsNoTracking()
                .Where(e => ids.Contains(e.PacienteId)
                    && (e.Estado == EstadoEntradaLista.Aguardando || e.Estado == EstadoEntradaLista.Ofertada))
                .Select(e => e.PacienteId).Distinct().ToListAsync(ct)
            : [];

        string Local(DateTime utc) =>
            HorarioDaClinica.ParaLocal(utc, fuso).ToString("yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture);

        return pacientes.Select(p =>
        {
            var x = consultas.FirstOrDefault(k => k.PacienteId == p.Id);
            var proxima = x is null ? null
                : new ProximaConsultaDto(x.Id, Local(x.Inicio), Local(x.Fim), x.Prof, TextosConsulta.Estado.Texto(x.Estado), x.Encaixe);
            var estaNaLista = naLista.Contains(p.Id);
            var acoes = new AcoesNaConversaDto(
                Confirmar: agenda && x is { Estado: EstadoConsulta.Agendada } && x.Inicio > agora,
                Remarcar: agenda && x is { Estado: EstadoConsulta.Agendada or EstadoConsulta.Confirmada },
                Marcar: agenda && x is null,
                ListaDeEspera: agenda && !estaNaLista);
            return new AgendaNaConversaDto(p.Id, p.Nome, proxima, estaNaLista, acoes);
        }).ToList();
    }

    /// <summary>O que dá para mandar agora, já decidido.</summary>
    private async Task<EnvioDaConversaDto> EnvioAsync(LinhaResumo c, CancellationToken ct)
    {
        if (c.Canal != CanalWhatsapp.CloudApi) return new EnvioDaConversaDto(true, null, null, [], Anexo(c, true, null));

        if (!await direitos.LiberadoAsync(contexto.ClinicaId, ct))
            return new EnvioDaConversaDto(false, OficialForaDoPlano.Motivo, null, [], Anexo(c, false, OficialForaDoPlano.Motivo));

        var agora = relogio.GetUtcNow().UtcDateTime;
        var aberta = Janela24h.PermiteTextoLivre(c.Canal, c.UltimaEntradaEm, agora);
        var dados = await DadosAsync(c, ct);

        var aprovados = await db.ModelosMensagem.AsNoTracking()
            .Where(m => m.Status == StatusModelo.Aprovado && m.WabaId == c.WabaId)
            .OrderBy(m => m.Nome)
            .Select(m => new { m.Id, m.Nome, m.Corpo, m.Variaveis })
            .ToListAsync(ct);
        var modelos = aprovados
            .Where(m => PreenchedorModelo.Faltando(m.Variaveis, dados).Count == 0)
            .Select(m => new ModeloParaConversaDto(m.Id, m.Nome, PreenchedorModelo.Preencher(m.Corpo, dados)))
            .ToList();

        return new EnvioDaConversaDto(aberta, aberta ? null : JanelaFechada,
            JanelaWhatsapp.De(c.Canal.ParaApi(), c.UltimaEntradaEm), modelos,
            Anexo(c, aberta, aberta ? null : AnexoForaDaJanela));
    }

    private static AnexoDaConversaDto Anexo(LinhaResumo c, bool pode, string? motivo) => new(
        pode, motivo, ValidadorMidia.TamanhoMaximoBytes,
        c.Canal == CanalWhatsapp.CloudApi ? ValidadorMidia.LimiteFotoOficialBytes : null,
        ValidadorMidia.TetoLegenda, ValidadorMidia.ParaEnviar.Keys.ToList());

    /// <summary>Na Fase 1 a conversa não tem paciente nem consulta: o nome é o do perfil do WhatsApp,
    /// e quem fala é a clínica.</summary>
    private async Task<DadosDoModelo> DadosAsync(LinhaResumo c, CancellationToken ct)
    {
        var clinica = await db.Clinicas.AsNoTracking()
            .Where(x => x.Id == contexto.ClinicaId).Select(x => x.Nome).FirstAsync(ct);
        return new DadosDoModelo(c.NomePerfil, clinica, null, null);
    }

    // ==================================================================== lida
    public async Task MarcarLidaAsync(long id, CancellationToken ct)
    {
        var n = await db.Conversas.Where(c => c.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.NaoLidas, 0), ct);
        if (n == 0) throw new NaoEncontradoException("Conversa não encontrada.");
        await avisos.ConversasMudaramAsync(contexto.ClinicaId);
    }

    // ==================================================================== enviar
    public async Task<EnvioDto> EnviarTextoAsync(long id, NovaMensagemTexto nova, CancellationToken ct)
    {
        var texto = (nova.Texto ?? "").Trim();
        if (texto.Length == 0) throw new RegraDeNegocioException("Escreva a mensagem.");
        if (texto.Length > TetoTexto)
            throw new RegraDeNegocioException($"A mensagem passa de {TetoTexto} caracteres.");

        var c = await ConversaAsync(id, ct);
        if (c.Canal == CanalWhatsapp.CloudApi)
        {
            await ExigirOficialLiberadoAsync(ct);
            if (!Janela24h.PermiteTextoLivre(c.Canal, c.UltimaEntradaEm, relogio.GetUtcNow().UtcDateTime))
                throw new RegraDeNegocioException(JanelaFechada, conflito: true);
        }

        var feito = await enviador.EnviarTextoAsync(Saida(c, texto, null), Destino(c), ct);
        return Dto(feito);
    }

    public async Task<EnvioDto> EnviarModeloAsync(long id, NovaMensagemModelo nova, CancellationToken ct)
    {
        var c = await ConversaAsync(id, ct);
        if (c.Canal != CanalWhatsapp.CloudApi)
            throw new RegraDeNegocioException(
                "Template é da API oficial. Por este número (QR Code), mande texto livre.", conflito: true);
        await ExigirOficialLiberadoAsync(ct);

        var modelo = await db.ModelosMensagem.AsNoTracking().FirstOrDefaultAsync(m => m.Id == nova.ModeloId, ct)
            ?? throw new NaoEncontradoException("Template não encontrado.");
        if (modelo.Status != StatusModelo.Aprovado)
            throw new RegraDeNegocioException("Este template ainda não foi aprovado pela Meta.", conflito: true);
        if (modelo.WabaId != c.WabaId)
            throw new RegraDeNegocioException(
                "Este template é de outra conta da Meta: não sai por este número.", conflito: true);
        // Só sai com todas as variáveis preenchidas; a conversa guarda o texto final que o paciente lê.
        var dados = await DadosAsync(c, ct);
        if (PreenchedorModelo.Faltando(modelo.Variaveis, dados).Count > 0)
            throw new RegraDeNegocioException(ModeloComHorario, conflito: true);
        var paraEnvio = new ModeloParaEnvio(modelo.Nome, modelo.Idioma, PreenchedorModelo.Valores(modelo.Variaveis, dados));
        var feito = await enviador.EnviarModeloAsync(
            Saida(c, PreenchedorModelo.Preencher(modelo.Corpo, dados), modelo.Id), Destino(c), paraEnvio, ct);
        return Dto(feito);
    }

    // ==================================================================== anexo
    /// <summary>Foto, PDF ou áudio da recepção. Recusa ANTES de gravar e de tocar o WhatsApp (409 com a
    /// frase): janela fechada, oficial fora do plano, tamanho, tipo pelo CONTEÚDO. O arquivo vai para o
    /// armazenamento privado da clínica, com a mesma retenção do que chega, e NUNCA vira prontuário:
    /// a conversa e o prontuário não se ligam.</summary>
    public async Task<EnvioDto> EnviarAnexoAsync(long id, AnexoParaEnviar anexo, CancellationToken ct)
    {
        var c = await ConversaAsync(id, ct);
        if (c.Canal == CanalWhatsapp.CloudApi)
        {
            await ExigirOficialLiberadoAsync(ct);
            if (!Janela24h.PermiteTextoLivre(c.Canal, c.UltimaEntradaEm, relogio.GetUtcNow().UtcDateTime))
                throw new RegraDeNegocioException(AnexoForaDaJanela, conflito: true);
        }

        var bytes = anexo.Conteudo;
        if (bytes.LongLength == 0) throw new RegraDeNegocioException("O arquivo está vazio.");
        if (!ValidadorMidia.TamanhoOk(bytes.LongLength))
            throw new RegraDeNegocioException(
                $"O arquivo tem {ValidadorMidia.Megas(bytes.LongLength)} MB, acima do limite de "
                + $"{ValidadorMidia.Megas(ValidadorMidia.TamanhoMaximoBytes)} MB do WhatsApp.");

        var mime = ValidadorMidia.DetectarTipo(bytes, anexo.MimeAnunciado);
        if (mime is null || !ValidadorMidia.ParaEnviar.TryGetValue(mime, out var tipo))
            throw new RegraDeNegocioException(ValidadorMidia.TipoNaoEnviavel);
        if (tipo.Tipo == TipoMidia.Imagem && c.Canal == CanalWhatsapp.CloudApi
            && bytes.LongLength > ValidadorMidia.LimiteFotoOficialBytes)
            throw new RegraDeNegocioException(
                $"A foto tem {ValidadorMidia.Megas(bytes.LongLength)} MB. Pela API oficial, foto vai até "
                + $"{ValidadorMidia.Megas(ValidadorMidia.LimiteFotoOficialBytes)} MB: diminua a foto ou mande como PDF.");

        var legenda = (anexo.Legenda ?? "").Trim();
        if (legenda.Length > 0 && tipo.Tipo == TipoMidia.Audio)
            throw new RegraDeNegocioException("Áudio vai sem legenda: mande o texto numa mensagem separada.");
        if (legenda.Length > ValidadorMidia.TetoLegenda)
            throw new RegraDeNegocioException($"A legenda passa de {ValidadorMidia.TetoLegenda} caracteres.");

        var nome = NomeDoArquivo(anexo.NomeArquivo, tipo.Extensao);
        var agora = relogio.GetUtcNow().UtcDateTime;
        var chave = await armazenamento.GravarAsync(contexto.ClinicaId, agora, bytes, ct);
        var arquivo = new AnexoDaSaida(tipo.Tipo, mime, nome, bytes.LongLength,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant(),
            chave, agora.AddDays(opcoesMidia.RetencaoDias));

        EnvioFeito feito;
        try
        {
            feito = await enviador.EnviarAnexoAsync(Saida(c, legenda, null) with { Anexo = arquivo }, Destino(c),
                bytes, tipo.MediaType, ct);
        }
        catch
        {
            // Sem a linha gravada, o arquivo seria órfão: dado de paciente sem retenção registrada.
            if (!await db.Midias.AsNoTracking().AnyAsync(m => m.Chave == chave, CancellationToken.None))
                armazenamento.Apagar(contexto.ClinicaId, chave);
            throw;
        }
        return Dto(feito);
    }

    /// <summary>Só o nome, sem pasta, sem caractere de controle, até 120 caracteres, com a extensão do
    /// tipo REAL (o paciente vê "exame.pdf", não "exame.exe").</summary>
    internal static string NomeDoArquivo(string? anunciado, string extensao)
    {
        var nome = Path.GetFileNameWithoutExtension((anunciado ?? "").Replace('\\', '/').Split('/').Last());
        nome = new string(nome.Where(ch => !char.IsControl(ch) && ch is not ('<' or '>' or ':' or '"' or '|' or '?' or '*')).ToArray()).Trim();
        if (nome.Length == 0) nome = "anexo";
        if (nome.Length > 120) nome = nome[..120].Trim();
        return nome + extensao;
    }

    private NovaSaida Saida(LinhaResumo c, string texto, long? modeloId) =>
        new(contexto.ClinicaId, c.Id, c.ConexaoId, c.InstanceName, OrigemMensagem.Manual, contexto.UsuarioId,
            texto, modeloId);

    /// <summary>Na API oficial, o `wa_id` que a própria Meta mandou; na Evolution, o telefone.</summary>
    private static string Destino(LinhaResumo c) =>
        c.Canal == CanalWhatsapp.CloudApi && c.WaId != null ? c.WaId : c.Telefone;

    private static EnvioDto Dto(EnvioFeito f) => new(f.MensagemId, f.Resultado switch
    {
        ResultadoEnvio.Enviada => "enviada",
        ResultadoEnvio.Incerta => "incerta",
        ResultadoEnvio.Descartada => "nao_saiu",
        _ => "falhou"
    }, f.Erro);

    /// <summary>409 antes de gravar: o oficial fora do plano só recebe (a frase de `OficialForaDoPlano`).</summary>
    private async Task ExigirOficialLiberadoAsync(CancellationToken ct)
    {
        if (!await direitos.LiberadoAsync(contexto.ClinicaId, ct))
            throw new RegraDeNegocioException(OficialForaDoPlano.Motivo, conflito: true);
    }

    // ==================================================================== opt-out
    /// <summary>O paciente pediu (ou desistiu de pedir) para não receber automática. Vale pelo número,
    /// nos dois canais, e só para a automática: a recepção continua respondendo.</summary>
    public async Task AlterarOptOutAsync(long id, AlteracaoOptOut alteracao, CancellationToken ct)
    {
        var c = await ConversaAsync(id, ct);
        var atual = await db.NumerosListaNegra.FirstOrDefaultAsync(n => n.TelefoneChave == c.TelefoneChave, ct);

        if (alteracao.Ativo)
        {
            if (atual != null) return;
            var motivo = string.IsNullOrWhiteSpace(alteracao.Motivo) ? null : alteracao.Motivo.Trim();
            if (motivo is { Length: > 200 }) throw new RegraDeNegocioException("O motivo passa de 200 caracteres.");

            db.NumerosListaNegra.Add(new NumeroListaNegra
            {
                ClinicaId = contexto.ClinicaId,
                TelefoneChave = c.TelefoneChave,
                Telefone = c.Telefone,
                Motivo = motivo,
                IncluidoPor = contexto.UsuarioId,
                CriadoEm = relogio.GetUtcNow().UtcDateTime
            });
            ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId,
                AcoesTrilha.OptOutIncluido, $"conversa:{c.Id}");
            // LGPD: o histórico do consentimento nunca se apaga, mesmo quando o opt-out sai.
            db.ConsentimentosMensagem.Add(new ConsentimentoMensagem
            {
                ClinicaId = contexto.ClinicaId, TelefoneChave = c.TelefoneChave, Acao = AcaoConsentimento.NaoQuerMensagem,
                Motivo = motivo, UsuarioId = contexto.UsuarioId, Quando = relogio.GetUtcNow().UtcDateTime
            });
        }
        else
        {
            if (atual == null) return;
            db.NumerosListaNegra.Remove(atual);
            ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId,
                AcoesTrilha.OptOutRemovido, $"conversa:{c.Id}");
            db.ConsentimentosMensagem.Add(new ConsentimentoMensagem
            {
                ClinicaId = contexto.ClinicaId, TelefoneChave = c.TelefoneChave, Acao = AcaoConsentimento.VoltouAReceber,
                Motivo = string.IsNullOrWhiteSpace(alteracao.Motivo) ? null : alteracao.Motivo.Trim()[..Math.Min(200, alteracao.Motivo.Trim().Length)],
                UsuarioId = contexto.UsuarioId, Quando = relogio.GetUtcNow().UtcDateTime
            });
        }

        await db.SaveChangesAsync(ct);
    }

    // ==================================================================== apoio
    private async Task<LinhaResumo> ConversaAsync(long id, CancellationToken ct) =>
        await Resumos(db.Conversas.AsNoTracking().Where(c => c.Id == id)).FirstOrDefaultAsync(ct)
        ?? throw new NaoEncontradoException("Conversa não encontrada.");
}
