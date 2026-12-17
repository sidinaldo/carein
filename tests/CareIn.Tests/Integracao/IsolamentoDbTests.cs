using CareIn.Core.Entidades;
using CareIn.Infra.Persistencia;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Tests.Integracao;

/// <summary>===================== DUAS CLÍNICAS NO MESMO DBCONTEXT =====================
///
/// O critério de merge da Fase 0: com as clínicas A e B no MESMO `DbContext`, trocando só o
/// contexto, A não lê nem escreve nada de B — nem por listagem, nem por id direto. E sem clínica no
/// contexto, nada aparece.
/// ======================================================================</summary>
[Collection("banco")]
public sealed class IsolamentoDbTests
{
    [Fact]
    public async Task A_CLINICA_A_NAO_LE_NADA_DA_B_NEM_POR_LISTAGEM_NEM_POR_ID()
    {
        var a = await Semente.ClinicaAsync("IsoA");
        var b = await Semente.ClinicaAsync("IsoB");
        var ctx = new ContextoMutavel();
        await using var db = BancoTeste.NovoContexto(ctx);

        ctx.ClinicaId = a.Id;
        Assert.All(await db.Usuarios.ToListAsync(), u => Assert.Equal(a.Id, u.ClinicaId));
        Assert.Equal(3, await db.Usuarios.CountAsync());
        Assert.Equal([a.Id], await db.Clinicas.Select(c => c.Id).ToListAsync());
        Assert.All(await db.EventosAcesso.ToListAsync(), e => Assert.Equal(a.Id, e.ClinicaId));

        // IDOR: o id da B, pedido direto, não existe para a A.
        Assert.Null(await db.Usuarios.FirstOrDefaultAsync(u => u.Id == b.Dono.Id));
        Assert.Null(await db.Clinicas.FirstOrDefaultAsync(c => c.Id == b.Id));
        Assert.Null(await db.Usuarios.FindAsync(b.Dono.Id));

        // Mesmo DbContext, outra clínica: agora é a B que aparece, e só ela.
        ctx.ClinicaId = b.Id;
        Assert.All(await db.Usuarios.AsNoTracking().ToListAsync(), u => Assert.Equal(b.Id, u.ClinicaId));
        Assert.NotNull(await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == b.Dono.Id));
        Assert.Null(await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == a.Dono.Id));
    }

    [Fact]
    public async Task SEM_CLINICA_NO_CONTEXTO_NADA_APARECE()
    {
        await Semente.ClinicaAsync("SemCtx");
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());

        Assert.Equal(0, await db.Usuarios.CountAsync());
        Assert.Equal(0, await db.Clinicas.CountAsync());
        Assert.Equal(0, await db.EventosAcesso.CountAsync());
        // ...e quem precisa enxergar sem clínica (login, webhook) diz isso EXPLICITAMENTE.
        Assert.True(await db.Usuarios.IgnoreQueryFilters().AnyAsync());
    }

    [Fact]
    public async Task LINHA_NOVA_NASCE_COM_A_CLINICA_DO_CONTEXTO()
    {
        var a = await Semente.ClinicaAsync("Nasce");
        var ctx = new ContextoMutavel { ClinicaId = a.Id };
        await using var db = BancoTeste.NovoContexto(ctx);

        var evento = new EventoAcesso { Acao = "teste", Quando = DateTime.UtcNow };
        db.EventosAcesso.Add(evento);
        await db.SaveChangesAsync();

        Assert.Equal(a.Id, evento.ClinicaId);
    }

    [Fact]
    public async Task A_CLINICA_A_NAO_CRIA_NEM_ALTERA_NEM_APAGA_NADA_DA_B()
    {
        var a = await Semente.ClinicaAsync("EscA");
        var b = await Semente.ClinicaAsync("EscB");
        var ctx = new ContextoMutavel { ClinicaId = a.Id };

        // Criar linha para a B.
        await using (var db = BancoTeste.NovoContexto(ctx))
        {
            db.EventosAcesso.Add(new EventoAcesso { ClinicaId = b.Id, Acao = "invasao", Quando = DateTime.UtcNow });
            await Assert.ThrowsAsync<IsolamentoVioladoException>(() => db.SaveChangesAsync());
        }

        // Alterar a linha da B montada à mão (o filtro de leitura não pega isto).
        await using (var db = BancoTeste.NovoContexto(ctx))
        {
            var forjado = new Usuario
            {
                Id = b.Dono.Id, ClinicaId = b.Id, Nome = "Invadido", Email = b.Dono.Email,
                SenhaHash = b.Dono.SenhaHash, Papel = PapelUsuario.Dono
            };
            db.Usuarios.Update(forjado);
            await Assert.ThrowsAsync<IsolamentoVioladoException>(() => db.SaveChangesAsync());
        }

        // Apagar a linha da B.
        await using (var db = BancoTeste.NovoContexto(ctx))
        {
            db.Usuarios.Remove(new Usuario { Id = b.Recepcionista.Id, ClinicaId = b.Id });
            await Assert.ThrowsAsync<IsolamentoVioladoException>(() => db.SaveChangesAsync());
        }

        // Mudar a clínica de uma linha da A para a B.
        await using (var db = BancoTeste.NovoContexto(ctx))
        {
            var meu = await db.Usuarios.FirstAsync(u => u.Id == a.Medico.Id);
            meu.ClinicaId = b.Id;
            // No usuário quem recusa primeiro é o próprio EF (clinica_id faz parte da chave
            // (id, clinica_id)); nas tabelas sem essa chave, é a guarda. As duas lançam
            // InvalidOperationException, e o que importa é que nada é gravado.
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        // Atualização em massa: o filtro vale também para ExecuteUpdate.
        await using (var db = BancoTeste.NovoContexto(ctx))
            await db.Usuarios.ExecuteUpdateAsync(s => s.SetProperty(u => u.Nome, "Renomeado em massa"));

        await using var conferencia = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = b.Id });
        var daB = await conferencia.Usuarios.ToListAsync();
        Assert.Equal(3, daB.Count);
        Assert.DoesNotContain(daB, u => u.Nome is "Invadido" or "Renomeado em massa");
        Assert.Equal(1, await conferencia.EventosAcesso.CountAsync());
    }

    [Fact]
    public async Task SEM_CLINICA_NO_CONTEXTO_LINHA_NOVA_PRECISA_DE_CLINICA_EXPLICITA()
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        db.EventosAcesso.Add(new EventoAcesso { Acao = "orfao", Quando = DateTime.UtcNow });
        await Assert.ThrowsAsync<IsolamentoVioladoException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task O_BANCO_NAO_DEIXA_UM_EVENTO_DA_A_APONTAR_PARA_UMA_PESSOA_DA_B()
    {
        var a = await Semente.ClinicaAsync("FkA");
        var b = await Semente.ClinicaAsync("FkB");
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());

        db.EventosAcesso.Add(new EventoAcesso
        {
            ClinicaId = a.Id, UsuarioId = b.Dono.Id, Acao = "cruzado", Quando = DateTime.UtcNow
        });
        var erro = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ((PostgresException)erro.InnerException!).SqlState);
    }

    [Fact]
    public async Task A_TRILHA_SO_RECEBE_INSERCAO_NO_DBCONTEXT_E_NO_BANCO()
    {
        var a = await Semente.ClinicaAsync("Trilha");
        var ctx = new ContextoMutavel { ClinicaId = a.Id };
        await using var db = BancoTeste.NovoContexto(ctx);

        var evento = await db.EventosAcesso.FirstAsync();
        evento.Acao = "adulterado";
        await Assert.ThrowsAsync<IsolamentoVioladoException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        // Por fora do DbContext, o gatilho do banco recusa.
        var erro = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM eventos_acesso WHERE clinica_id = {a.Id}"));
        Assert.Contains("so recebe insercoes", erro.MessageText);
    }
}
