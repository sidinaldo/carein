using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>A equipe da clínica. Tudo aqui passa pelo filtro global: um id de outra clínica
/// simplesmente não é encontrado (404), igual a um id que não existe.</summary>
public sealed class ServicoEquipe(
    CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, IEsquecerSessao sessoes) : IServicoEquipe
{
    public async Task<IReadOnlyList<MembroEquipe>> ListarAsync(CancellationToken ct) =>
        (await db.Usuarios.AsNoTracking().OrderBy(u => u.Nome).ToListAsync(ct)).Select(Dto).ToList();

    public async Task<MembroEquipe> ObterAsync(long id, CancellationToken ct) =>
        Dto(await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct)
            ?? throw new NaoEncontradoException());

    public async Task<MembroEquipe> CriarAsync(NovoMembro novo, CancellationToken ct)
    {
        var email = Validacao.Email(novo.Email);
        var usuario = new Usuario
        {
            // Sem ClinicaId: a guarda do DbContext preenche com a do contexto.
            Nome = Validacao.Nome(novo.Nome),
            Email = email,
            Papel = Validacao.Papel(novo.Papel),
            SenhaHash = HashSenha.Gerar(Validacao.Senha(novo.SenhaInicial)),
            CriadoEm = relogio.GetUtcNow().UtcDateTime
        };

        // O e-mail é único no sistema todo (é ele que acha a clínica no login).
        if (await db.Usuarios.IgnoreQueryFilters().AnyAsync(u => u.Email == email, ct))
            throw new RegraDeNegocioException("Este e-mail já tem acesso ao CareIn.", conflito: true);

        db.Usuarios.Add(usuario);
        await db.SaveChangesAsync(ct);

        ServicoTrilha.Registrar(db, relogio, usuario.ClinicaId, contexto.UsuarioId, AcoesTrilha.UsuarioCriado,
            $"usuario:{usuario.Id}");
        await db.SaveChangesAsync(ct);
        return Dto(usuario);
    }

    public async Task<MembroEquipe> MudarPapelAsync(long id, NovoPapel novo, CancellationToken ct)
    {
        var papel = Validacao.Papel(novo.Papel);
        var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == id, ct)
                      ?? throw new NaoEncontradoException();

        if (usuario.Papel == papel) return Dto(usuario);

        if (usuario.Papel == PapelUsuario.Dono
            && !await db.Usuarios.AnyAsync(u => u.Id != id && u.Ativo && u.Papel == PapelUsuario.Dono, ct))
            throw new RegraDeNegocioException(
                "A clínica ficaria sem dono. Promova outra pessoa a dono antes.", conflito: true);

        usuario.Papel = papel;
        // O acesso mudou: os logins abertos desta pessoa caem na próxima requisição.
        usuario.VersaoSessao++;
        ServicoTrilha.Registrar(db, relogio, usuario.ClinicaId, contexto.UsuarioId, AcoesTrilha.PapelAlterado,
            $"usuario:{usuario.Id}:{Papeis.Texto(papel)}");
        await db.SaveChangesAsync(ct);
        sessoes.Esquecer(usuario.Id);
        return Dto(usuario);
    }

    private static MembroEquipe Dto(Usuario u) =>
        new(u.Id, u.Nome, u.Email, Papeis.Texto(u.Papel), u.Ativo, u.UltimoAcessoEm);
}
