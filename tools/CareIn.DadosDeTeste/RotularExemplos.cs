using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

/// <summary>Troca os nomes deixados por testes ("TV teste…", "Teste … (Claude)", modelo "teste_qa_…", número "QA oficial")
/// por nomes de exemplo, em UMA clínica de demonstração. Só muda nome: não apaga nem desliga nada.
/// Sem `aplicar`, apenas mostra o que mudaria.</summary>
static class RotularExemplos
{
    public static async Task<int> RodarAsync(CareInDbContext db, string slug, bool aplicar)
    {
        var clinica = await db.Clinicas.IgnoreQueryFilters().Where(c => c.Slug == slug)
            .Select(c => new { c.Id, c.Nome }).SingleOrDefaultAsync();
        if (clinica is null) { Console.Error.WriteLine($"Não existe clínica com o endereço '{slug}'."); return 1; }
        // Pedido do Sidinaldo em 23/12/2026: a Clínica Bem Viver não pode ser tocada; na demonstração só a "Demo".
        if (!clinica.Nome.Contains("Demo", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine($"A clínica '{clinica.Nome}' não é a de demonstração (o nome precisa ter \"Demo\"). Nada foi mudado.");
            return 1;
        }
        Console.WriteLine($"{clinica.Nome} ({slug}):");
        var mudancas = 0;

        var tvs = await db.PaineisTv.IgnoreQueryFilters().Where(t => t.ClinicaId == clinica.Id)
            .Select(t => new { t.Id, t.Nome }).OrderBy(t => t.Id).ToListAsync();
        var nomes = tvs.Select(t => t.Nome).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tvs.Where(t => DeTeste(t.Nome)))
        {
            var novo = Livre(nomes, n => n == 1 ? "TV da recepção (exemplo)" : $"TV da recepção {n} (exemplo)");
            Mostrar("TV", t.Nome, novo);
            if (aplicar) await db.PaineisTv.IgnoreQueryFilters().Where(x => x.ClinicaId == clinica.Id && x.Id == t.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Nome, novo));
        }

        var numeros = await db.Conexoes.IgnoreQueryFilters().Where(c => c.ClinicaId == clinica.Id)
            .Select(c => new { c.Id, c.Nome }).OrderBy(c => c.Id).ToListAsync();
        nomes = numeros.Select(c => c.Nome).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var c in numeros.Where(c => c.Nome.StartsWith("QA ", StringComparison.OrdinalIgnoreCase)))
        {
            var novo = Livre(nomes, n => n == 1 ? "Recepção (exemplo)" : $"Recepção {n} (exemplo)");
            Mostrar("Número", c.Nome, novo);
            if (aplicar) await db.Conexoes.IgnoreQueryFilters().Where(x => x.ClinicaId == clinica.Id && x.Id == c.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Nome, novo));
        }

        var modelos = await db.ModelosMensagem.IgnoreQueryFilters().Where(m => m.ClinicaId == clinica.Id)
            .Select(m => new { m.Id, m.Nome, m.IdMeta }).OrderBy(m => m.Id).ToListAsync();
        nomes = modelos.Select(m => m.Nome).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var m in modelos.Where(m => m.Nome.StartsWith("teste_qa", StringComparison.OrdinalIgnoreCase)))
        {
            // O nome é a identidade do modelo na Meta: trocar só aqui faria o envio falhar.
            if (m.IdMeta is not null) { Console.WriteLine($"  Modelo '{m.Nome}': fica como está, porque já existe na Meta com este nome."); continue; }
            var novo = Livre(nomes, n => n == 1 ? "exemplo_lembrete_da_consulta" : $"exemplo_lembrete_da_consulta_{n}");
            Mostrar("Modelo", m.Nome, novo);
            if (aplicar) await db.ModelosMensagem.IgnoreQueryFilters().Where(x => x.ClinicaId == clinica.Id && x.Id == m.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Nome, novo));
        }

        Console.WriteLine(mudancas == 0 ? "  Nenhum nome de teste para trocar."
            : aplicar ? $"  {mudancas} nome(s) trocado(s)." : $"  {mudancas} nome(s) seriam trocados. Rode com --aplicar para trocar.");
        return 0;

        void Mostrar(string tipo, string de, string para) { mudancas++; Console.WriteLine($"  {tipo}: '{de}' vira '{para}'"); }
    }

    /// <summary>"TV teste…" e as que o Claude deixou ("Teste PR15 (Claude)").</summary>
    private static bool DeTeste(string tv) => tv.StartsWith("TV teste", StringComparison.OrdinalIgnoreCase)
        || (tv.StartsWith("Teste ", StringComparison.OrdinalIgnoreCase) && tv.EndsWith("(Claude)", StringComparison.OrdinalIgnoreCase));

    private static string Livre(HashSet<string> usados, Func<int, string> nome)
    {
        var n = 1;
        while (!usados.Add(nome(n))) n++;
        return nome(n);
    }
}
