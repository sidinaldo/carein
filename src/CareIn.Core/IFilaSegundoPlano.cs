namespace CareIn.Core;

/// <summary>Trabalho que não pode segurar a resposta HTTP (adaptado do Nexora).
///
/// ⚠️ FILA EM MEMÓRIA, UMA TENTATIVA, SEM RETRY. Serve para o que pode se perder num deploy (um
/// e-mail de aviso). Lembrete de consulta NÃO entra aqui: na Fase 3 ele vai para uma outbox no
/// banco, com retry e envio único — um lembrete perdido é uma falta a mais.</summary>
public interface IFilaSegundoPlano
{
    void Enfileirar(Func<IServiceProvider, CancellationToken, Task> trabalho);
}
