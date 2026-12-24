using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using CareIn.Core.Servicos;

namespace CareIn.Core.Implantacao;

/// <summary>===================== DA PLANILHA PARA LINHAS DE TEXTO =====================
/// Lê o que a clínica tem: células coladas do Excel, CSV (vírgula, ponto e vírgula ou tabulação) e .xlsx
/// (só a primeira aba). Devolve texto; o que cada coluna significa é de quem chama.
///
/// ⚠️ O arquivo vem de fora. O .xlsx é um ZIP com XML: por isso o teto do que se descompacta e o XML sem
/// DTD nem recurso externo. Fórmula não é calculada: vale o último valor que o Excel gravou.
/// ==============================================================================</summary>
public static class LeitorDePlanilha
{
    public const int MaxBytes = 2 * 1024 * 1024;
    private const long MaxDescompactado = 40L * 1024 * 1024;
    private const int MaxColunas = 60;

    public static List<string[]> DoArquivo(byte[] bytes, string? nome, int maxLinhas)
    {
        if (bytes.Length == 0) throw new RegraDeNegocioException("O arquivo está vazio.");
        if (bytes.Length > MaxBytes) throw new RegraDeNegocioException("O arquivo passa de 2 MB. Divida a planilha em partes.");
        if (bytes is [0x50, 0x4B, 0x03, 0x04, ..]) return DoXlsx(bytes, maxLinhas);
        // O .xls antigo (OLE) e qualquer binário: diz o que fazer em vez de mostrar lixo.
        if (bytes is [0xD0, 0xCF, 0x11, 0xE0, ..] || bytes.Take(4096).Contains((byte)0) || nome?.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) == true)
            throw NaoLido();
        return DoTexto(Decodificar(bytes), maxLinhas);
    }

    public static List<string[]> DoTexto(string texto, int maxLinhas)
    {
        texto = texto.TrimStart('\uFEFF');
        var separador = Separador(texto);
        var linhas = new List<string[]>();
        var celulas = new List<string>();
        var atual = new StringBuilder();
        var entreAspas = false;

        void FecharLinha()
        {
            celulas.Add(atual.ToString()); atual.Clear();
            Juntar(linhas, celulas, maxLinhas);
            celulas.Clear();
        }
        for (var i = 0; i < texto.Length; i++)
        {
            var c = texto[i];
            if (entreAspas)
            {
                if (c != '"') atual.Append(c);
                else if (i + 1 < texto.Length && texto[i + 1] == '"') { atual.Append('"'); i++; }
                else entreAspas = false;
            }
            else if (c == '"' && atual.Length == 0) entreAspas = true;
            else if (c == separador) { celulas.Add(atual.ToString()); atual.Clear(); }
            else if (c == '\n') FecharLinha();
            else if (c != '\r') atual.Append(c);
        }
        if (atual.Length > 0 || celulas.Count > 0) FecharLinha();
        return linhas;
    }

    /// <summary>O separador da primeira linha com conteúdo. Tabulação vence: é o que vem ao colar do Excel.</summary>
    private static char Separador(string texto)
    {
        var primeira = texto.Split('\n').FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? "";
        if (primeira.Contains('\t')) return '\t';
        return primeira.Count(c => c == ';') >= Math.Max(1, primeira.Count(c => c == ',')) ? ';' : ',';
    }

    internal static string Decodificar(byte[] bytes)
    {
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); } // o CSV do Excel em português
    }

    private static void Juntar(List<string[]> linhas, List<string> celulas, int maxLinhas)
    {
        var limpas = celulas.Take(MaxColunas).Select(c => c.Replace('\u00A0', ' ').Trim()).ToArray();
        if (limpas.All(c => c.Length == 0)) return;
        // +1: a linha de título não conta como dado.
        if (linhas.Count > maxLinhas) throw new RegraDeNegocioException($"A planilha passa de {maxLinhas} linhas. Divida em partes.");
        linhas.Add(limpas);
    }

    // ==================================================================== .xlsx
    private static List<string[]> DoXlsx(byte[] bytes, int maxLinhas)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            var textos = zip.GetEntry("xl/sharedStrings.xml") is { } s ? TextosCompartilhados(s) : [];
            var aba = zip.GetEntry(CaminhoDaPrimeiraAba(zip)) ?? throw NaoLido();
            var linhas = new List<string[]>();
            using var x = Abrir(aba);
            var celulas = new List<string>();
            while (x.Read())
            {
                if (x.NodeType == XmlNodeType.Element && x.LocalName == "row") celulas.Clear();
                else if (x.NodeType == XmlNodeType.EndElement && x.LocalName == "row") Juntar(linhas, celulas, maxLinhas);
                else if (x.NodeType == XmlNodeType.Element && x.LocalName == "c")
                {
                    var coluna = Coluna(x.GetAttribute("r")) ?? celulas.Count;
                    var tipo = x.GetAttribute("t");
                    var valor = Valor(x, tipo, textos);
                    if (coluna >= MaxColunas) continue;
                    while (celulas.Count <= coluna) celulas.Add("");
                    celulas[coluna] = valor;
                }
            }
            return linhas;
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or FormatException or OverflowException) { throw NaoLido(); }
    }

    private static string Valor(XmlReader x, string? tipo, List<string> textos)
    {
        if (x.IsEmptyElement) return "";
        var valor = new StringBuilder();
        var fundo = x.Depth;
        var dentro = false;
        while (x.Read() && !(x.NodeType == XmlNodeType.EndElement && x.Depth == fundo))
        {
            if (x.NodeType is XmlNodeType.Element or XmlNodeType.EndElement && x.LocalName is "v" or "t")
                dentro = x.NodeType == XmlNodeType.Element && x.LocalName is "v" or "t" && !x.IsEmptyElement;
            else if (dentro && x.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace or XmlNodeType.CDATA) valor.Append(x.Value);
        }
        var bruto = valor.ToString();
        if (tipo == "s") return int.TryParse(bruto, out var i) && i >= 0 && i < textos.Count ? textos[i] : "";
        // Telefone e CPF digitados como número: 84988887777 pode vir gravado como 8.4988887777E10.
        if (tipo is null or "n" && bruto.Contains('E') && decimal.TryParse(bruto, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
            return n.ToString("0.##########", CultureInfo.InvariantCulture);
        return tipo == "e" ? "" : bruto;
    }

    private static List<string> TextosCompartilhados(ZipArchiveEntry entrada)
    {
        var lista = new List<string>();
        using var x = Abrir(entrada);
        StringBuilder? item = null;
        bool texto = false, fonetica = false;
        while (x.Read())
        {
            if (x.NodeType == XmlNodeType.Element)
            {
                if (x.LocalName == "si") { if (x.IsEmptyElement) lista.Add(""); else item = new StringBuilder(); }
                else if (x.LocalName == "rPh") fonetica = !x.IsEmptyElement;
                else if (x.LocalName == "t") texto = !x.IsEmptyElement;
            }
            else if (x.NodeType == XmlNodeType.EndElement)
            {
                if (x.LocalName == "si" && item is not null) { lista.Add(item.ToString()); item = null; }
                else if (x.LocalName == "rPh") fonetica = false;
                else if (x.LocalName == "t") texto = false;
            }
            else if (texto && !fonetica && x.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace or XmlNodeType.CDATA)
                item?.Append(x.Value);
        }
        return lista;
    }

    /// <summary>A primeira aba na ordem em que a pessoa vê, que nem sempre é o arquivo `sheet1.xml`.</summary>
    private static string CaminhoDaPrimeiraAba(ZipArchive zip)
    {
        const string padrao = "xl/worksheets/sheet1.xml";
        if (zip.GetEntry("xl/workbook.xml") is not { } livro || zip.GetEntry("xl/_rels/workbook.xml.rels") is not { } relacoes) return padrao;
        string? id = null;
        using (var x = Abrir(livro))
            while (id is null && x.Read())
                if (x.NodeType == XmlNodeType.Element && x.LocalName == "sheet")
                    id = x.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships");
        using var r = Abrir(relacoes);
        while (id is not null && r.Read())
            if (r.NodeType == XmlNodeType.Element && r.LocalName == "Relationship" && r.GetAttribute("Id") == id && r.GetAttribute("Target") is { } alvo)
                return alvo.StartsWith('/') ? alvo[1..] : "xl/" + alvo;
        return padrao;
    }

    /// <summary>"C12" -> 2.</summary>
    private static int? Coluna(string? referencia)
    {
        var n = 0;
        foreach (var c in referencia ?? "")
        {
            if (c is < 'A' or > 'Z' || n > MaxColunas * 26) break;
            n = n * 26 + (c - 'A' + 1);
        }
        return n == 0 ? null : n - 1;
    }

    private static XmlReader Abrir(ZipArchiveEntry e) => XmlReader.Create(new Limitado(e.Open(), MaxDescompactado),
        new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = true });

    private static RegraDeNegocioException NaoLido() =>
        new("Não foi possível ler este arquivo. Salve a planilha como Excel (.xlsx) ou CSV, ou copie as células e cole aqui.");

    /// <summary>Para de ler quando o descompactado passa do teto: o tamanho anotado no ZIP pode mentir.</summary>
    private sealed class Limitado(Stream dentro, long teto) : Stream
    {
        private long lidos;
        public override int Read(byte[] buffer, int offset, int count) => Contar(dentro.Read(buffer, offset, count));
        public override int Read(Span<byte> buffer) => Contar(dentro.Read(buffer));
        private int Contar(int n) => (lidos += n) > teto ? throw new InvalidDataException("Planilha grande demais.") : n;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => lidos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) dentro.Dispose(); base.Dispose(disposing); }
    }
}
