namespace CareIn.Core.Entidades;

/// <summary>Toda entidade de tenant implementa isto. O `CareInDbContext` aplica o filtro global
/// e a guarda de escrita a TODA entidade que a implementa, por convenção — esquecer o filtro numa
/// tabela nova não é possível, e o `ModeloIsolamentoTests` confere que nenhuma ficou de fora.</summary>
public interface IPertenceAClinica
{
    long ClinicaId { get; set; }
}
