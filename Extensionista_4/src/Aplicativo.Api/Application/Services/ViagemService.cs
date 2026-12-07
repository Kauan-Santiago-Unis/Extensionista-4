using System.Data;
using System.Linq.Expressions;
using Aplicativo.Api.Authorization;
using Aplicativo.Api.Data.Context;
using Aplicativo.Api.Data.Repository;
using Aplicativo.Api.Services;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Domain.Model;
using Aplicativo.Core.Validation;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Aplicativo.Api.Application.Services;

public sealed class ViagemService(LogTrackDbContext db)
{
    private static readonly Expression<Func<Viagem, ViagemDto>> Projetar = x => new(
        x.Id, x.VeiculoId, x.Veiculo.Placa, x.RotaId, x.Rota.Origem, x.Rota.Destino, x.MotoristaId,
        x.Motorista.Nome, x.HodometroInicialKm, x.HodometroFinalKm,
        DateTime.SpecifyKind(x.IniciadaEmUtc, DateTimeKind.Utc), ComoUtc(x.FinalizadaEmUtc), x.Status);

    private static readonly Func<Viagem, ViagemDto> ParaDto = Projetar.Compile();

    public async Task<IReadOnlyList<ViagemDto>> ListarAsync(
        Guid usuarioId, bool gerenciaFrota, StatusViagem? status, int pagina, int tamanho,
        CancellationToken cancellationToken)
    {
        var consulta = ConsultarViagens(usuarioId, gerenciaFrota).AsNoTracking();
        if (status.HasValue)
            consulta = consulta.Where(x => x.Status == status.Value);

        return await consulta.OrderByDescending(x => x.IniciadaEmUtc)
            .ThenBy(x => x.Id)
            .Skip((pagina - 1) * tamanho)
            .Take(tamanho)
            .Select(Projetar)
            .ToArrayAsync(cancellationToken);
    }

    public Task<ViagemDto?> ObterAsync(Guid id, Guid usuarioId, bool gerenciaFrota, CancellationToken cancellationToken) =>
        ConsultarViagens(usuarioId, gerenciaFrota)
            .AsNoTracking()
            .Where(x => x.Id == id)
            .Select(Projetar)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<ViagemFinanceiraDto>> ListarParaFinanceiroAsync(
        int pagina, int tamanho, CancellationToken cancellationToken) =>
        await db.Viagens.AsNoTracking()
            .OrderByDescending(x => x.IniciadaEmUtc)
            .ThenBy(x => x.Id)
            .Skip((pagina - 1) * tamanho)
            .Take(tamanho)
            .Select(x => new ViagemFinanceiraDto(x.Id, x.Veiculo.Placa, x.Rota.Origem,
                x.Rota.Destino, DateTime.SpecifyKind(x.IniciadaEmUtc, DateTimeKind.Utc)))
            .ToArrayAsync(cancellationToken);

    public async Task<ViagemDto> AbrirAsync(AbrirViagemCommand comando, CancellationToken cancellationToken)
    {
        if (comando.Id == Guid.Empty)
            throw new ViagemInvalidaException("Informe um identificador válido.");

        if (comando.Id is Guid id && await ObterAsync(id, comando.MotoristaId, false, cancellationToken) is { } existente)
            return ConfirmarAbertura(comando, existente);

        try
        {
            return await CadastrarAsync(comando, cancellationToken);
        }
        catch (DbUpdateException ex) when (comando.Id.HasValue && ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            var confirmada = await ObterAsync(comando.Id.Value, comando.MotoristaId, false, cancellationToken);
            if (confirmada is null)
                throw new ConflitoCadastroException("O identificador já pertence a outra viagem.", ex);
            return ConfirmarAbertura(comando, confirmada);
        }
    }

    public async Task<OpcoesViagemDto> ListarOpcoesAsync(Guid usuarioId, bool gerenciaFrota, CancellationToken token)
    {
        var veiculos = await db.Veiculos.AsNoTracking()
            .Where(x => x.Status != StatusVeiculo.Disponivel ||
                (!db.Manutencoes.Any(m => m.VeiculoId == x.Id && m.Status == StatusManutencao.Pendente) &&
                 !db.Viagens.Any(v => v.VeiculoId == x.Id && v.Status == StatusViagem.EmAndamento)))
            .OrderBy(x => x.Placa)
            .Select(x => new VeiculoViagemDto(x.Id, x.Placa, x.HodometroKm, x.Status)).ToArrayAsync(token);
        var rotas = await db.Rotas.AsNoTracking().OrderBy(x => x.Origem).ThenBy(x => x.Destino).ThenBy(x => x.Id)
            .Select(x => new RotaDto(x.Id, x.Origem, x.Destino, x.DistanciaEstimadaKm)).ToArrayAsync(token);
        var motoristas = await ModuleAuthorization.UsuariosComModulo(db, AuthorizationCatalog.Viagens).AsNoTracking()
            .Where(x => gerenciaFrota || x.Id == usuarioId).OrderBy(x => x.Nome).ThenBy(x => x.Id)
            .Select(x => new MotoristaViagemDto(x.Id, x.Nome)).ToArrayAsync(token);
        return new(veiculos, rotas, motoristas);
    }

    private async Task<ViagemDto> CadastrarAsync(AbrirViagemCommand comando, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        // Serialize openings for this driver even when the requests use different vehicles.
        var motorista = await db.Usuarios
            .FromSql($"SELECT * FROM dbo.Usuario WITH (UPDLOCK, HOLDLOCK) WHERE Id = {comando.MotoristaId}")
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ViagemInvalidaException("O motorista informado não existe.");
        var veiculo = await db.ObterVeiculoComBloqueioAsync(comando.VeiculoId, cancellationToken);
        if (veiculo is null)
            throw new ViagemInvalidaException("O veículo informado não existe.");
        if (comando.Id is Guid id && await ObterAsync(id, comando.MotoristaId, false, cancellationToken) is { } existente)
            return ConfirmarAbertura(comando, existente);

        if (veiculo.Status != StatusVeiculo.Disponivel ||
            await db.Viagens.AnyAsync(x => x.VeiculoId == veiculo.Id && x.Status == StatusViagem.EmAndamento, cancellationToken) ||
            await TemManutencoesPendentesAsync(veiculo.Id, cancellationToken))
        {
            throw new ConflitoCadastroException("O veículo não está disponível para uma nova viagem.");
        }

        if (comando.HodometroInicialKm < veiculo.HodometroKm)
            throw new ConflitoCadastroException("O hodômetro inicial não pode ser menor que o valor atual do veículo.");

        var rota = await db.Rotas.FindAsync([comando.RotaId], cancellationToken)
            ?? throw new ViagemInvalidaException("A rota informada não existe.");
        if (!await ModuleAuthorization.UsuariosComModulo(db, AuthorizationCatalog.Viagens)
            .AnyAsync(x => x.Id == motorista.Id, cancellationToken))
            throw new ViagemInvalidaException("Selecione um motorista ativo com acesso ao módulo de viagens.");

        var iniciadaEm = DataOperacao(comando.IniciadaEmUtc);
        if (await db.Viagens.AnyAsync(x => x.MotoristaId == motorista.Id &&
            (x.Status == StatusViagem.EmAndamento || x.FinalizadaEmUtc > iniciadaEm), cancellationToken))
            throw new ConflitoCadastroException("O motorista já possui outra viagem no período informado.");
        if (comando.IniciadaEmUtc.HasValue && await db.Viagens.AnyAsync(x => x.VeiculoId == veiculo.Id &&
            x.FinalizadaEmUtc > iniciadaEm, cancellationToken))
            throw new ConflitoCadastroException("A abertura é anterior ao fechamento de outra viagem deste veículo.");

        var viagem = new Viagem
        {
            Id = comando.Id ?? Guid.NewGuid(),
            VeiculoId = veiculo.Id,
            Veiculo = veiculo,
            RotaId = rota.Id,
            Rota = rota,
            MotoristaId = motorista.Id,
            Motorista = motorista,
            HodometroInicialKm = comando.HodometroInicialKm,
            IniciadaEmUtc = iniciadaEm
        };

        veiculo.HodometroKm = viagem.HodometroInicialKm;
        veiculo.Status = StatusVeiculo.EmViagem;
        db.Viagens.Add(viagem);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return ParaDto(viagem);
    }

    public async Task<ViagemDto?> FecharAsync(
        Guid id, Guid usuarioId, bool gerenciaFrota, int hodometroFinalKm, CancellationToken cancellationToken,
        DateTimeOffset? finalizadaEmUtc = null)
    {
        var veiculoId = await ConsultarViagens(usuarioId, gerenciaFrota)
            .Where(x => x.Id == id)
            .Select(x => (Guid?)x.VeiculoId)
            .SingleOrDefaultAsync(cancellationToken);
        if (!veiculoId.HasValue)
            return null;

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var veiculo = await db.ObterVeiculoComBloqueioAsync(veiculoId.Value, cancellationToken);
        var viagem = await ConsultarViagens(usuarioId, gerenciaFrota)
            .Include(x => x.Veiculo)
            .Include(x => x.Rota)
            .Include(x => x.Motorista)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (veiculo is null || viagem is null)
            return null;

        if (viagem.Status == StatusViagem.Concluida)
        {
            if (viagem.HodometroFinalKm != hodometroFinalKm)
                throw new ConflitoCadastroException("A viagem já foi concluída com outro hodômetro final.");

            return ParaDto(viagem);
        }

        try
        {
            _ = TripValidation.Distance(viagem.HodometroInicialKm, hodometroFinalKm);
        }
        catch (ArgumentException ex)
        {
            throw new ViagemInvalidaException(ex.Message);
        }

        if (veiculo.Status != StatusVeiculo.EmViagem || hodometroFinalKm < veiculo.HodometroKm)
            throw new ConflitoCadastroException("O estado ou o hodômetro atual do veículo impede o fechamento da viagem.");

        var agora = DataOperacao(finalizadaEmUtc);
        if (agora < viagem.IniciadaEmUtc)
            throw new ConflitoCadastroException("A data de fechamento deve ser posterior ou igual à de abertura.");

        viagem.Status = StatusViagem.Concluida;
        viagem.HodometroFinalKm = hodometroFinalKm;
        viagem.FinalizadaEmUtc = agora;
        veiculo.HodometroKm = hodometroFinalKm;
        veiculo.Status = await TemManutencoesPendentesAsync(veiculo.Id, cancellationToken)
            ? StatusVeiculo.EmManutencao
            : StatusVeiculo.Disponivel;

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ParaDto(viagem);
    }

    private IQueryable<Viagem> ConsultarViagens(Guid usuarioId, bool gerenciaFrota) =>
        gerenciaFrota ? db.Viagens : db.Viagens.Where(x => x.MotoristaId == usuarioId);

    private Task<bool> TemManutencoesPendentesAsync(Guid veiculoId, CancellationToken cancellationToken) =>
        db.Manutencoes.AnyAsync(x => x.VeiculoId == veiculoId && x.Status == StatusManutencao.Pendente, cancellationToken);

    private static DateTime? ComoUtc(DateTime? data) =>
        data is DateTime valor ? DateTime.SpecifyKind(valor, DateTimeKind.Utc) : null;

    private static DateTime DataOperacao(DateTimeOffset? informada)
    {
        var agora = DateTime.UtcNow;
        if (!informada.HasValue) return agora;
        var data = informada.Value.UtcDateTime;
        if (data == DateTime.MinValue || data > agora)
            throw new ViagemInvalidaException("Informe uma data de operação válida e que não esteja no futuro.");
        return data;
    }

    private static ViagemDto ConfirmarAbertura(AbrirViagemCommand comando, ViagemDto existente)
    {
        if (existente.VeiculoId != comando.VeiculoId || existente.RotaId != comando.RotaId ||
            existente.MotoristaId != comando.MotoristaId || existente.HodometroInicialKm != comando.HodometroInicialKm ||
            (comando.IniciadaEmUtc.HasValue && existente.IniciadaEmUtc != comando.IniciadaEmUtc.Value.UtcDateTime))
            throw new ConflitoCadastroException("Já existe uma viagem com esse identificador e dados diferentes.");
        return existente;
    }
}

internal sealed class ViagemInvalidaException(string mensagem) : Exception(mensagem);
