using System.Net;
using Aplicativo.Mobile.Data.Local;
using Aplicativo.Mobile.Services.Api;
using Aplicativo.Mobile.Services.Sync;
using Aplicativo.Mobile.Views;
using static Aplicativo.Mobile.Views.Ui;

namespace Aplicativo.Mobile;

public partial class FleetPage
{
    private readonly SemaphoreSlim workspaceSyncGate = new(1, 1);
    private CancellationTokenSource? workspaceLifetime;
    private IDispatcherTimer? syncTimer;
    private bool syncRequestedAgain;
    private List<PendingSyncOperation> syncPending = [];

    private void StartWorkspaceSync()
    {
        workspaceLifetime = new CancellationTokenSource();
        syncTimer = Dispatcher.CreateTimer();
        syncTimer.Interval = TimeSpan.FromSeconds(15);
        syncTimer.Tick += OnSyncTick;
        syncTimer.Start();
    }

    private void StopWorkspaceSync()
    {
        if (syncTimer is not null)
        {
            syncTimer.Stop();
            syncTimer.Tick -= OnSyncTick;
            syncTimer = null;
        }
        workspaceLifetime?.Cancel();
        workspaceLifetime?.Dispose();
        workspaceLifetime = null;
        syncPending = [];
        syncRequestedAgain = false;
    }

    private async void OnSyncTick(object? sender, EventArgs args)
    {
        if (DateTime.UtcNow >= nextAccessRefresh && Connectivity.Current.NetworkAccess != NetworkAccess.None)
            _ = RefreshAccessAsync();
        await SynchronizeWorkspaceAsync(repeatIfBusy: false);
    }

    private async Task SynchronizeWorkspaceAsync(bool repeatIfBusy = true)
    {
        if (workspaceLifetime is null || activeStore is not { IsDemo: false } workspace)
            return;

        var token = workspaceLifetime.Token;
        if (!await workspaceSyncGate.WaitAsync(0))
        {
            if (repeatIfBusy) syncRequestedAgain = true;
            return;
        }

        var categories = Can("category");
        var payments = Can("payment");
        var debts = Can("finance");
        var vehicles = Can("fleet");
        var manageVehicles = Can("manageFleet");
        var maintenances = Can("maintenance");
        var routes = Can("route");
        var trips = Can("trips");
        var localCategories = workspace.Data.Categories.ToArray();
        var localPayments = workspace.PaymentCatalog.ToArray();
        var localDebts = workspace.Data.Debts.ToArray();
        var localMovements = workspace.Data.Transactions.ToArray();
        var localVehicles = workspace.Data.Vehicles.ToArray();
        var localMaintenances = workspace.Data.Maintenances.ToArray();
        var localRoutes = workspace.Data.Routes.ToArray();
        var localTrips = workspace.Data.Trips.ToArray();
        var localFuel = workspace.Data.Refuelings.ToArray();
        var logisticsChanged = false;
        try
        {
            syncRequestedAgain = false;
            if (Connectivity.Current.NetworkAccess != NetworkAccess.None && (categories || payments || debts || vehicles || maintenances || routes || trips))
            {
                var outbox = new OutboxProcessor(database);
                if (vehicles)
                {
                    var vehicleSync = new VehicleSynchronizer(outbox, new VehicleApiClient(SendForAccountAsync));
                    await vehicleSync.RunAsync(workspace, token, manageVehicles);
                }
                var catalogs = new CatalogSynchronizer(outbox, new CatalogApiClient(SendForAccountAsync));
                await catalogs.RunAsync(workspace, categories, payments, token);
                if (maintenances)
                {
                    var sync = new MaintenanceSynchronizer(outbox, new MaintenanceApiClient(SendForAccountAsync));
                    await sync.RunAsync(workspace, token);
                }
                if (routes)
                {
                    var sync = new RouteSynchronizer(outbox, new RouteApiClient(SendForAccountAsync));
                    await sync.RunAsync(workspace, token);
                }
                if (trips)
                {
                    var sync = new TripSynchronizer(outbox, new TripApiClient(SendForAccountAsync));
                    await sync.RunAsync(workspace, token);
                }
                if (manageVehicles)
                {
                    var sync = new FuelSynchronizer(outbox, new FuelApiClient(SendForAccountAsync));
                    await sync.RunAsync(workspace, token);
                }
                if (debts)
                {
                    if (await WorkspaceReadSynchronizer.FinanceTripsAsync(
                            workspace, new MovementApiClient(SendReadForAccountAsync), token) &&
                        ReferenceEquals(activeStore, workspace) && !token.IsCancellationRequested &&
                        Navigation.ModalStack.LastOrDefault() is RecordForm form)
                        form.RefreshFinanceTrips();

                    var debtSync = new DebtSynchronizer(outbox, new DebtApiClient(SendForAccountAsync));
                    await debtSync.RunAsync(workspace, token);
                    var movementSync = new MovementSynchronizer(outbox, new MovementApiClient(SendForAccountAsync));
                    await movementSync.RunAsync(workspace, token);
                }
                if (tab == 0 && Can("logisticsDashboard"))
                {
                    var (start, end) = SelectedLogisticsPeriod;
                    logisticsChanged = await WorkspaceReadSynchronizer.LogisticsAsync(
                        workspace, new LogisticsDashboardApiClient(SendReadForAccountAsync), start, end, token);
                    logisticsChanged &= SelectedLogisticsPeriod == (start, end);
                }
            }

            token.ThrowIfCancellationRequested();
            var pending = (await database.PendingAsync(workspace.Scope))
                .Where(x => FleetStore.IsCatalogOperation(x.Kind) || DebtSynchronizer.IsDebtOperation(x) ||
                    FleetStore.IsMovementKind(x.Kind) || VehicleSynchronizer.IsVehicleOperation(x) ||
                    FleetStore.IsMaintenanceKind(x.Kind) || RouteSynchronizer.IsRouteOperation(x) ||
                    FleetStore.IsTripKind(x.Kind) || FuelSynchronizer.IsFuelOperation(x)).ToList();
            token.ThrowIfCancellationRequested();
            var statusChanged = !pending.Select(OperationStatus).SequenceEqual(syncPending.Select(OperationStatus));
            syncPending = pending;
            var maintenanceChanged = !localMaintenances.SequenceEqual(workspace.Data.Maintenances);
            var fuelChanged = !localFuel.SequenceEqual(workspace.Data.Refuelings);
            if (tab == 1 && (statusChanged || !localVehicles.SequenceEqual(workspace.Data.Vehicles)) ||
                tab == 2 && (statusChanged || maintenanceChanged) || tab == 3 && (statusChanged || fuelChanged) ||
                tab == 4 && (maintenanceChanged || fuelChanged) ||
                (tab is 6 or 7) && (statusChanged || !localRoutes.SequenceEqual(workspace.Data.Routes)) ||
                tab == 6 && !localTrips.SequenceEqual(workspace.Data.Trips) ||
                (tab is 8 or 9) && (statusChanged || !localCategories.SequenceEqual(workspace.Data.Categories) ||
                !localPayments.SequenceEqual(workspace.PaymentCatalog)) ||
                (tab is 4 or 10) && (statusChanged || !localMovements.SequenceEqual(workspace.Data.Transactions) ||
                    tab == 10 && !localDebts.SequenceEqual(workspace.Data.Debts)))
                Render();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or SQLite.SQLiteException or HttpRequestException or WebException or System.Net.Sockets.SocketException or OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine("Sincronização de cadastros indisponível: " + ex.GetType().Name);
        }
        finally
        {
            workspaceSyncGate.Release();
            if (!token.IsCancellationRequested && tab == 0 && ReferenceEquals(activeStore, workspace) &&
                (logisticsChanged || !localTrips.SequenceEqual(workspace.Data.Trips) ||
                 !localRoutes.SequenceEqual(workspace.Data.Routes) ||
                 !localFuel.SequenceEqual(workspace.Data.Refuelings) ||
                 !localMovements.SequenceEqual(workspace.Data.Transactions) ||
                 !localMaintenances.SequenceEqual(workspace.Data.Maintenances)))
                Render();
            if (syncRequestedAgain)
                _ = SynchronizeWorkspaceAsync();
        }

        async Task<HttpResponseMessage> SendReadForAccountAsync(HttpRequestMessage request, CancellationToken requestToken)
        {
            var response = await SendForAccountAsync(request, requestToken);
            if (response.StatusCode == HttpStatusCode.Forbidden && ReferenceEquals(activeStore, workspace))
                _ = RefreshAccessAsync();
            return response;
        }

        async Task<HttpResponseMessage> SendForAccountAsync(HttpRequestMessage request, CancellationToken requestToken)
        {
            requestToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(activeStore, workspace) || session is not { } account ||
                account.ExpiresAt <= DateTime.UtcNow)
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);

            return await authService.SendApiAsync(request, account.AccessToken, requestToken);
        }
    }

    private static (string, string?) OperationStatus(PendingSyncOperation operation) => (operation.Id, operation.LastError);

    private void AddSyncStatus(VerticalStackLayout card, string kind, string prefix = "")
    {
        var pending = syncPending.SingleOrDefault(x => x.Kind == kind);
        if (pending is not null)
            card.Add(Card(Stack(Text(prefix + "Sincronização pendente", 13, Color.FromArgb("#795316"), true),
                Text(pending.LastError ?? "Salvo neste dispositivo. Aguardando envio.", 12, Ink),
                Button("Tentar sincronizar agora", async () => await RetrySyncOperationAsync(kind), true)),
                Color.FromArgb("#FFF3D8")));
    }

    private async Task RetrySyncOperationAsync(string kind)
    {
        if (activeStore is not { IsDemo: false } workspace)
            return;

        await workspaceSyncGate.WaitAsync();
        try
        {
            if (!ReferenceEquals(activeStore, workspace)) return;
            var operation = (await database.PendingAsync(workspace.Scope)).SingleOrDefault(x => x.Kind == kind);
            if (operation is null) return;
            operation.NextAttemptUtc = DateTime.UtcNow;
            operation.LastError = null;
            await (await database.GetConnectionAsync()).UpdateAsync(operation);
        }
        finally { workspaceSyncGate.Release(); }

        await SynchronizeWorkspaceAsync();
    }
}
