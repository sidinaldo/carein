namespace CareIn.Core.Servicos;

/// <summary>Recusa esperada, com frase para gente. O `FiltroRegraDeNegocio` da Api traduz para
/// HTTP: 400 (entrada errada), 409 (o estado atual impede) ou 404 (não existe — ou existe em
/// outra clínica, o que para quem pergunta é a mesma coisa).</summary>
public class RegraDeNegocioException(string mensagem, bool conflito = false) : Exception(mensagem)
{
    public bool Conflito { get; } = conflito;
}

/// <summary>Não encontrado NESTA clínica. ⚠️ Nunca diferenciar "não existe" de "é de outra
/// clínica": a diferença já seria um vazamento (confirma que o id existe).</summary>
public class NaoEncontradoException(string mensagem = "Não encontrado.") : Exception(mensagem);

/// <summary>Recurso que a clínica não tem e não pode ligar sozinha (o WhatsApp oficial, liberado só
/// pelo operador). Sai como 403, com a frase.</summary>
public class RecursoNaoLiberadoException(string mensagem) : Exception(mensagem);
