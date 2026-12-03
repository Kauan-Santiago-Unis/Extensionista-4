using System.Linq.Expressions;
using Aplicativo.Api.Data.Context;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Domain.Model;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Aplicativo.Api.Application.Services;

public sealed class VeiculoService(LogTrackDbContext db)
{
    private const string PlacaDuplicada = "Já existe um veículo com essa placa.";
    private static readonly Expression<Func<Veiculo, VeiculoDto>> Projetar = x => new(
        x.Id, x.Placa, x.Marca, x.Modelo, x.AnoFabricacao, x.CapacidadeToneladas, x.HodometroKm, x.Status);

    public async Task<IReadOnlyList<VeiculoDto>> ListarAsync(
        string? busca, StatusVeiculo? status, int pagina, int tamanho, CancellationToken cancellationToken)
    {
        var consulta = db.Veiculos.AsNoTracking();
        if (status.HasValue)
            consulta = consulta.Where(x => x.Status == status.Value);
        if (!string.IsNullOrWhiteSpace(busca))
        {
            var termo = busca.Trim();
            var termoPlaca = termo.Replace("-", "").Replace(" ", "").ToUpperInvariant();
            consulta = consulta.Where(x => x.Marca.Contains(termo) || x.Modelo.Contains(termo) ||
                (termoPlaca.Length > 0 && x.Placa.Replace("-", "").Contains(termoPlaca)));
        }

        return await consulta.OrderBy(x => x.Placa)
            .Skip((pagina - 1) * tamanho)
            .Take(tamanho)
            .Select(Projetar)
            .ToArrayAsync(cancellationToken);
    }

    public Task<VeiculoDto?> ObterAsync(Guid id, CancellationToken cancellationToken) =>
        db.Veiculos.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(Projetar)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<VeiculoDto> CriarAsync(SalvarVeiculoCommand comando, CancellationToken cancellationToken)
    {
        if (comando.Id == Guid.Empty)
            throw new VeiculoInvalidoException("Informe um identificador válido.");

        var placa = ValidarCadastro(comando);
        var status = comando.Status ?? StatusVeiculo.Disponivel;
        if (!StatusManual(status))
            throw new VeiculoInvalidoException("Cadastre o veículo como Disponível ou Inativo.");

        if (comando.Id is Guid id && await ObterAsync(id, cancellationToken) is { } existente)
            return existente;

        var veiculo = new Veiculo
        {
            Id = comando.Id ?? Guid.NewGuid(),
            Placa = placa,
            Marca = comando.Marca.Trim(),
            Modelo = comando.Modelo.Trim(),
            AnoFabricacao = comando.AnoFabricacao,
            CapacidadeToneladas = comando.CapacidadeToneladas,
            HodometroKm = comando.HodometroKm,
            Status = status
        };
        db.Veiculos.Add(veiculo);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            if (comando.Id.HasValue && await ObterAsync(veiculo.Id, cancellationToken) is { } confirmado)
                return confirmado;
            throw new ConflitoCadastroException(PlacaDuplicada, ex);
        }

        return new VeiculoDto(
            veiculo.Id, veiculo.Placa, veiculo.Marca, veiculo.Modelo, veiculo.AnoFabricacao,
            veiculo.CapacidadeToneladas, veiculo.HodometroKm, veiculo.Status);
    }

    public async Task<VeiculoDto?> AtualizarAsync(
        Guid id, SalvarVeiculoCommand comando, CancellationToken cancellationToken)
    {
        var atual = await ObterAsync(id, cancellationToken);
        if (atual is null)
            return null;

        var placa = ValidarCadastro(comando);
        var status = comando.Status ?? atual.Status;
        if (status != atual.Status && !StatusManual(status))
            throw new VeiculoInvalidoException("Os status Em viagem e Em manutenção são definidos pelas operações da frota.");
        if (comando.HodometroKm < atual.HodometroKm)
            throw new ConflitoCadastroException("O hodômetro não pode ser menor que o valor atual.");
        if (!StatusManual(atual.Status) && (status != atual.Status || comando.HodometroKm != atual.HodometroKm))
            throw new ConflitoCadastroException("Conclua a operação da frota antes de alterar o status ou o hodômetro.");

        var marca = comando.Marca.Trim();
        var modelo = comando.Modelo.Trim();
        int alterados;
        try
        {
            // A edição não sobrescreve um hodômetro ou estado operacional alterado em paralelo.
            alterados = await db.Veiculos
                .Where(x => x.Id == id && x.Status == atual.Status && x.HodometroKm == atual.HodometroKm)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.Placa, placa)
                    .SetProperty(x => x.Marca, marca)
                    .SetProperty(x => x.Modelo, modelo)
                    .SetProperty(x => x.AnoFabricacao, comando.AnoFabricacao)
                    .SetProperty(x => x.CapacidadeToneladas, comando.CapacidadeToneladas)
                    .SetProperty(x => x.HodometroKm, comando.HodometroKm)
                    .SetProperty(x => x.Status, status), cancellationToken);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflitoCadastroException(PlacaDuplicada, ex);
        }
        if (alterados == 0)
            throw new ConflitoCadastroException("O estado do veículo mudou durante a edição. Consulte o registro novamente.");

        return new VeiculoDto(id, placa, marca, modelo, comando.AnoFabricacao, comando.CapacidadeToneladas,
            comando.HodometroKm, status);
    }

    private static bool StatusManual(StatusVeiculo status) =>
        status is StatusVeiculo.Disponivel or StatusVeiculo.Inativo;

    private static string ValidarCadastro(SalvarVeiculoCommand comando)
    {
        var placa = ValidacaoVeiculo.NormalizarPlaca(comando.Placa)
            ?? throw new VeiculoInvalidoException("Use uma placa válida no formato ABC-1234 ou ABC-1D23.");

        if (comando.AnoFabricacao < 1900 || comando.AnoFabricacao > DateTime.UtcNow.Year + 1)
            throw new VeiculoInvalidoException("Informe um ano de fabricação entre 1900 e o próximo ano.");
        if (!ValidacaoVeiculo.CapacidadeValida(comando.CapacidadeToneladas))
        {
            throw new VeiculoInvalidoException("Informe uma capacidade positiva de até 999.999.999,999 toneladas, com no máximo três casas decimais.");
        }
        if (comando.HodometroKm < 0)
            throw new VeiculoInvalidoException("O hodômetro deve ser igual ou superior a zero.");

        return placa;
    }
}

internal sealed class VeiculoInvalidoException(string mensagem) : Exception(mensagem);
