using System.Globalization;
using System.Text.RegularExpressions;
using Aplicativo.Core.Application.Command;
using Aplicativo.Core.Application.DTO;
using Aplicativo.Core.Common.Validation;
using Aplicativo.Core.Domain.Enum;
using Aplicativo.Core.Models;
using Aplicativo.Mobile.Data.Local;
using static Aplicativo.Mobile.Views.Ui;

namespace Aplicativo.Mobile.Views;

internal sealed class RecordForm : ContentPage
{
    private readonly string kind;
    private readonly FleetStore store;
    private readonly Action refresh;
    private readonly Func<bool> allowed;
    private readonly object? editing;
    private readonly Dictionary<string, Entry> inputs = [];
    private readonly Dictionary<string, Picker> choices = [];
    private readonly Dictionary<string, Button> choiceButtons = [];
    private readonly HashSet<string> optional = [];
    private const string FormatoData = "dd'/'MM'/'yyyy";
    private readonly DatePicker date = new() { Date = DateTime.Today, MaximumDate = DateTime.Today, Format = FormatoData };
    private readonly DatePicker due = new() { Date = DateTime.Today, Format = FormatoData };
    private readonly Switch hasDue = new();
    private readonly Label error = Text("", 13, Red);
    private readonly Button save;
    private readonly VerticalStackLayout fields = new() { Spacing = 16, Padding = 24, MaximumWidthRequest = 620, HorizontalOptions = LayoutOptions.Fill };
    private byte[]? receiptBytes;
    private string? receiptExtension, receiptPath;
    private readonly string actor;
    private List<FinancialCategory> categoryOptions = [];
    private List<FormaPagamentoDto> paymentOptions = [];
    private List<Guid> tripIds = [];
    private Label? financeTripHint;
    private List<Guid> debtIds = [];
    private List<Vehicle> vehicleOptions = [];
    private List<RoutePlan> routeOptions = [];
    private List<DemoUser> driverOptions = [];
    private readonly OpcoesViagemDto? tripOptions;
    private readonly bool managesFleet;
    private readonly Func<bool> canUseOperationalTrips;
    private bool IntegratedMovement => kind == "transaction" && !store.IsDemo &&
        (editing is not Transaction current || current.Source == FleetStore.MovementSource);

    public RecordForm(string kind, FleetStore store, Action refresh, Func<bool>? allowed = null, object? editing = null,
        string actor = "admin", OpcoesViagemDto? tripOptions = null, bool managesFleet = false,
        Func<bool>? canUseOperationalTrips = null)
    {
        this.kind = kind; this.store = store; this.refresh = refresh; this.allowed = allowed ?? (() => true); this.editing = editing; this.actor = actor;
        this.tripOptions = tripOptions;
        this.managesFleet = managesFleet;
        this.canUseOperationalTrips = canUseOperationalTrips ?? (() => false);
        BackgroundColor = Ui.Background;
        var title = kind switch { "vehicle" => editing is null ? "Novo veículo" : "Editar veículo", "maintenance" => "Nova manutenção", "fuel" => "Novo abastecimento", "transaction" => editing is null ? "Nova movimentação" : "Editar movimentação", "route" => editing is null ? "Nova rota" : "Editar rota", "trip" => "Abrir viagem", "debt" => "Nova dívida", "category" => "Categoria", "payment" => "Forma de pagamento", "company" => "Dados da empresa", _ => "Meu perfil" };
        fields.Add(BackHeading(Text(title, 22, bold: true), async () => await ConfirmExitAsync()));
        if (store.IsDemo)
            fields.Add(Text("Demonstração local. Campos opcionais estão identificados.", 12, Muted));
        switch (kind)
        {
            case "vehicle":
                Input("plate", "Placa", "ABC-1D23"); Input("brand", "Marca", "Fiat"); Input("model", "Modelo", "Strada");
                Input("year", "Ano de fabricação", "2024", true); Input("capacity", "Capacidade de carga (toneladas)", "0,7", true); Input("mileage", "Hodômetro", "0", true);
                inputs["plate"].MaxLength = 8;
                inputs["plate"].TextChanged += (_, e) =>
                {
                    var entry = inputs["plate"];
                    var original = e.NewTextValue ?? string.Empty;
                    var formatted = ValidacaoVeiculo.FormatarPlacaParcial(original);
                    if (original == formatted) return;
                    // O teclado Android ainda processa o texto neste evento. Adiar a troca evita
                    // invalidar os índices usados pelo EmojiTextWatcher do sistema.
                    entry.Dispatcher.Dispatch(() =>
                    {
                        if (entry.Text != original) return;
                        entry.Text = formatted;
                        entry.CursorPosition = formatted.Length;
                    });
                };
                var active = editing is Vehicle item && item.Status is "Em viagem" or "Em manutenção";
                Choice("status", "Situação", active ? [((Vehicle)editing!).Status] : ["Disponível", "Inativo"]);
                if (editing is Vehicle vehicle)
                {
                    inputs["plate"].Text = vehicle.Plate;
                    inputs["brand"].Text = vehicle.Brand;
                    inputs["model"].Text = vehicle.Model;
                    inputs["year"].Text = vehicle.Year.ToString(CultureInfo.InvariantCulture);
                    inputs["capacity"].Text = vehicle.CapacityTons.ToString(CultureInfo.GetCultureInfo("pt-BR"));
                    inputs["mileage"].Text = vehicle.Mileage.ToString(CultureInfo.InvariantCulture);
                    choices["status"].SelectedItem = vehicle.Status;
                    choices["status"].IsEnabled = !active;
                    inputs["mileage"].IsEnabled = !active;
                }
                fields.Add(Text("Em viagem e Em manutenção são definidos pelas operações correspondentes.", 12, Muted));
                break;
            case "maintenance":
                Vehicles(maintenanceReady: !store.IsDemo);
                Input("description", "Serviço", "Troca de óleo"); Input("cost", "Valor total (R$)", "280,00", true);
                Choice("paymentStatus", "Pagamento", ["Pendente", "Pago/Recebido"]);
                if (store.IsDemo) Payments();
                else
                {
                    CatalogPayments();
                    var today = ValidacaoFinanceira.DataLocal(DateTime.UtcNow).ToDateTime(TimeOnly.MinValue);
                    date.MaximumDate = today;
                    date.Date = today;
                }
                DateField("Data da manutenção"); DueField(); break;
            case "fuel":
                Vehicles(); Choice("fuel", "Combustível", ["Diesel", "Gasolina", "Etanol", "GNV"]);
                Input("liters", "Quantidade (litros; m³ para GNV)", "50", true);
                Input("cost", "Valor pago (R$)", "325,00", true);
                DateField("Data do pagamento / abastecimento");
                if (store.IsDemo) Trips();
                else
                {
                    var today = ValidacaoFinanceira.DataLocal(DateTime.UtcNow).ToDateTime(TimeOnly.MinValue);
                    date.MaximumDate = today;
                    date.Date = today;
                    Choice("trip", "Vincular à viagem (opcional)", ["Sem vínculo"]);
                    choices["trip"].SelectedIndex = 0;
                    choices["plate"].SelectedIndexChanged += (_, _) => RefreshFuelTrips();
                }
                break;
            case "transaction":
                Input("description", "Descrição", "Frete - Cliente ABC"); Choice("type", "Tipo", ["Entrada", "Saída"]);
                Choice("category", "Categoria", []);
                UpdateCategoryChoice();
                choices["type"].SelectedIndexChanged += (_, _) => ReloadCategories();
                var previous = editing as Transaction;
                if (IntegratedMovement)
                {
                    CatalogPayments(previous?.PaymentMethodId, previous?.PaymentMethod);
                    DebtLinks(previous?.DebtId);
                    var today = ValidacaoFinanceira.DataLocal(DateTime.UtcNow).ToDateTime(TimeOnly.MinValue);
                    date.MaximumDate = today;
                    date.Date = today;
                }
                else Payments();
                Input("cost", "Valor (R$)", "1.500,00", true); Choice("paymentStatus", "Status", ["Pendente", "Pago/Recebido"]);
                DateField("Data de pagamento/recebimento (se quitado)"); DueField(); Trips(previous?.TripId); Receipt();
                if (editing is Transaction tx)
                {
                    inputs["description"].Text = tx.Description; inputs["cost"].Text = Math.Abs(tx.Amount).ToString(CultureInfo.GetCultureInfo("pt-BR"));
                    choices["type"].SelectedItem = tx.Amount > 0 ? "Entrada" : "Saída";
                    choices["category"].SelectedIndex = IntegratedMovement
                        ? categoryOptions.FindIndex(c => c.Id == tx.CategoryId) + 1
                        : categoryOptions.FindIndex(c => c.Id == tx.CategoryId || c.Title == tx.Category);
                    if (!IntegratedMovement) choices["payment"].SelectedItem = tx.PaymentMethod;
                    choices["paymentStatus"].SelectedItem = tx.Status;
                    date.Date = tx.PaidAt ?? tx.Date; hasDue.IsToggled = tx.DueDate.HasValue; due.Date = tx.DueDate ?? DateTime.Today;
                    if (IntegratedMovement && tx.PaidAt.HasValue)
                    {
                        choices["paymentStatus"].IsEnabled = false;
                        date.IsEnabled = false;
                    }
                    receiptPath = tx.ReceiptPath;
                }
                break;
            case "route":
                Input("origin", "Origem (cidade/UF)", "São Paulo/SP");
                Input("destination", "Destino (cidade/UF)", "Campinas/SP");
                Input("km", "Distância estimada (km)", "99,00", true);
                inputs["origin"].MaxLength = inputs["destination"].MaxLength = 200;
                if (editing is RoutePlan existingRoute)
                {
                    inputs["origin"].Text = existingRoute.Origin;
                    inputs["destination"].Text = existingRoute.Destination;
                    inputs["km"].Text = existingRoute.EstimatedKm.ToString("N2", Brazilian);
                }
                break;
            case "trip":
                if (tripOptions is not null)
                {
                    Choice("plate", "Veículo", tripOptions.Veiculos.Select(x => x.Placa).ToArray());
                    Choice("route", "Rota", tripOptions.Rotas.Select(x => $"{x.Origem} → {x.Destino}").ToArray());
                    Choice("driver", "Motorista responsável", tripOptions.Motoristas.Select(x => x.Nome).ToArray());
                    Input("mileage", "Hodômetro inicial", "0", true);
                    choices["plate"].SelectedIndexChanged += (_, _) =>
                    {
                        var index = choices["plate"].SelectedIndex;
                        if (index >= 0) inputs["mileage"].Text = tripOptions.Veiculos[index].HodometroKm.ToString(CultureInfo.InvariantCulture);
                    };
                    if (tripOptions.Motoristas.Count == 1) choices["driver"].SelectedIndex = 0;
                    break;
                }
                Vehicles(true);
                routeOptions = store.Data.Routes.ToList();
                Choice("route", "Rota", routeOptions.Select(r => r.ToString()).ToArray());
                driverOptions = store.Data.Users.Where(u => u.Approved && u.Role == "Operador/Motorista" &&
                    (actor != "driver" || u.Id == actor) && FleetStore.DriverAvailable(store.Data, u.Id)).ToList();
                Choice("driver", "Motorista responsável", driverOptions.Select(u => u.Name).ToArray());
                Input("mileage", "Hodômetro inicial", "0", true); break;
            case "debt":
                Input("description", "Descrição", "Financiamento do caminhão"); Input("count", "Quantidade de parcelas (1 a 360)", "12", true); Input("cost", "Valor de cada parcela (R$)", "1.000,00", true);
                Input("early", "Quitação antecipada (opcional, R$)", "", true, true);
                categoryOptions = store.Data.Categories.Where(c => c.Active && c.Type == "Saída").ToList();
                Choice("category", "Categoria da Movimentação", categoryOptions.Select(c => c.Title).ToArray());
                if (store.IsDemo)
                    Payments();
                else
                    CatalogPayments();
                fields.Add(Stack(Text("Vencimento da primeira parcela", 13, bold: true), DateButton(due, "Vencimento da primeira parcela")));
                var total = Text("Total: R$ 0,00", 18, Blue, true); fields.Add(total);
                void UpdateTotal(object? s, TextChangedEventArgs e) { try { total.Text = $"Total: {(Integer("count", 1, 360) * Amount("cost")).ToString("C2", CultureInfo.GetCultureInfo("pt-BR"))}"; } catch (ArgumentException) { total.Text = "Preencha quantidade e valor para calcular."; } }
                inputs["count"].TextChanged += UpdateTotal; inputs["cost"].TextChanged += UpdateTotal; break;
            case "category":
                Input("title", "Título", "Pedágio"); Choice("type", "Tipo", ["Entrada", "Saída"]);
                if (editing is FinancialCategory cat) { inputs["title"].Text = cat.Title; choices["type"].SelectedItem = cat.Type; }
                break;
            case "payment":
                Input("title", "Nome", "Dinheiro");
                if (editing is FormaPagamentoDto payment) inputs["title"].Text = payment.Nome;
                break;
            default: Input("name", kind == "company" ? "Nome da empresa" : "Nome completo", "Nome"); inputs["name"].Text = kind == "company" ? store.Data.CompanyName : store.Data.UserName; break;
        }
        error.IsVisible = false; fields.Add(error);
        save = Button("Salvar", async () => await Save()); fields.Add(save);
        Content = new ScrollView { Content = fields };
    }
    private void Input(string key, string title, string placeholder, bool number = false, bool isOptional = false)
    {
        var entry = new Entry { Placeholder = placeholder, Keyboard = number ? Keyboard.Numeric : Keyboard.Default, TextColor = Ink, PlaceholderColor = Muted, FontSize = 15, MaxLength = 120 };
        if (key is "cost" or "early" or "capacity" or "liters" or "km")
        {
            var twoDecimals = key is "cost" or "early" or "km";
            entry.Unfocused += (_, _) =>
            {
                if (TryDecimal(entry.Text?.Trim() ?? "", out var value) &&
                    (!twoDecimals || decimal.Round(value, 2) == value))
                    entry.Text = value.ToString(twoDecimals ? "N2" : "#,##0.############################", Brazilian);
            };
        }
        SemanticProperties.SetDescription(entry, title); inputs[key] = entry; if (isOptional) optional.Add(key);
        fields.Add(Stack(Text(title, 13, bold: true), Card(entry, padding: new Thickness(10, 0))));
    }
    private void Choice(string key, string title, string[] options)
    {
        const string prompt = "Selecione uma opção";
        var picker = new Picker
        {
            Title = prompt,
            ItemsSource = options,
            IsVisible = false
        };
        var select = Button(prompt + "  ▾", async () =>
        {
            if (!picker.IsEnabled) return;
            var items = picker.ItemsSource?.Cast<string>().ToArray() ?? [];
            var selected = await SelectionPage.ShowAsync(this, title, items, picker.SelectedIndex);
            if (selected is int index) picker.SelectedIndex = index;
        }, true);
        select.HorizontalOptions = LayoutOptions.Fill;
        select.SetBinding(IsEnabledProperty, new Binding(nameof(Picker.IsEnabled), source: picker));
        picker.SelectedIndexChanged += (_, _) =>
            select.Text = (picker.SelectedItem?.ToString() ?? prompt) + "  ▾";
        SemanticProperties.SetDescription(select, title);
        choices[key] = picker;
        choiceButtons[key] = select;
        fields.Add(Stack(Text(title, 13, bold: true), select));
    }
    private bool confirmingExit;
    protected override bool OnBackButtonPressed()
    {
        _ = ConfirmExitAsync();
        return true;
    }
    private async Task ConfirmExitAsync()
    {
        if (confirmingExit || !save.IsEnabled) return;
        confirmingExit = true;
        try
        {
            if (await DisplayAlertAsync("Sair do formulário?", "Os dados não salvos serão perdidos.", "Descartar e sair", "Continuar editando"))
                await Navigation.PopModalAsync();
        }
        finally { confirmingExit = false; }
    }
    private void Vehicles(bool availableOnly = false, bool maintenanceReady = false)
    {
        vehicleOptions = store.Data.Vehicles.Where(v => (!availableOnly || v.Status == "Disponível") &&
            (!maintenanceReady || v.Status is "Disponível" or "Em manutenção")).ToList();
        Choice("plate", "Veículo", vehicleOptions.Select(x => x.Plate).ToArray());
    }
    private void Payments() => Choice("payment", "Forma de pagamento", store.Data.PaymentMethods.ToArray());
    private void CatalogPayments(Guid? currentId = null, string? currentName = null)
    {
        paymentOptions = store.PaymentCatalog.Where(p => p.Ativo || p.Id == currentId).ToList();
        if (currentId is Guid id && paymentOptions.All(x => x.Id != id))
            paymentOptions.Add(new(id, currentName ?? "Forma vinculada", false));
        Choice("payment", "Forma de pagamento", ["Selecione uma forma de pagamento", .. paymentOptions.Select(x => x.Nome)]);
        choices["payment"].SelectedIndex = paymentOptions.FindIndex(x => x.Id == currentId) + 1;
    }
    private void Trips(Guid? currentId = null)
    {
        if (IntegratedMovement)
        {
            Choice("trip", "Vincular à viagem (opcional)", []);
            financeTripHint = Text("", 12, Muted);
            fields.Add(financeTripHint);
            ShowFinanceTrips(currentId);
            return;
        }

        var trips = store.Data.Trips.ToList();
        tripIds = trips.Select(x => x.Id).ToList();
        var labels = trips.Select(TripLabel).ToList();
        if (currentId is Guid id && !tripIds.Contains(id))
        {
            tripIds.Add(id);
            labels.Add($"Viagem vinculada • {id.ToString()[..6]}");
        }
        Choice("trip", "Vincular à viagem (opcional)", ["Sem vínculo", .. labels]);
        choices["trip"].SelectedIndex = currentId.HasValue ? tripIds.IndexOf(currentId.Value) + 1 : 0;
    }

    internal void RefreshFinanceTrips()
    {
        if (financeTripHint is not null)
            ShowFinanceTrips(TripId);
    }

    private void ShowFinanceTrips(Guid? selectedId)
    {
        var picker = choices["trip"];
        if (!allowed())
        {
            picker.IsEnabled = false;
            picker.ItemsSource = null;
            tripIds.Clear();
            financeTripHint!.IsVisible = false;
            return;
        }

        var options = (store.FinancialTrips ?? []).Select(x =>
        {
            var start = x.IniciadaEmUtc.ToLocalTime();
            return (x.Id, Start: start, Label: $"{x.Placa} • {x.Origem} → {x.Destino} • {start:dd/MM HH:mm}");
        });
        if (canUseOperationalTrips())
            options = options.Concat(store.Data.Trips.Select(x => (x.Id, Start: x.StartedAt, Label: TripLabel(x))));

        var trips = options.DistinctBy(x => x.Id).OrderByDescending(x => x.Start).ThenBy(x => x.Id).ToArray();
        var ids = trips.Select(x => x.Id).ToList();
        var labels = trips.Select(x => x.Label).ToList();
        if (selectedId is Guid id && !ids.Contains(id))
        {
            ids.Add(id);
            labels.Add($"Viagem vinculada • {id.ToString()[..6]}");
        }
        picker.IsEnabled = true;
        var items = new[] { "Sem vínculo" }.Concat(labels).ToArray();
        if (picker.ItemsSource is not string[] previous || !previous.SequenceEqual(items) || !tripIds.SequenceEqual(ids))
        {
            tripIds = ids;
            picker.ItemsSource = items;
            picker.SelectedIndex = selectedId.HasValue ? tripIds.IndexOf(selectedId.Value) + 1 : 0;
        }
        financeTripHint!.Text = store.FinancialTrips is null
            ? "Conecte-se para sincronizar as viagens disponíveis para vínculo."
            : "Nenhuma viagem disponível para vínculo.";
        financeTripHint.IsVisible = trips.Length == 0;
    }

    private void RefreshFuelTrips()
    {
        var index = choices["plate"].SelectedIndex;
        List<Trip> trips = index < 0 ? [] : store.Data.Trips.Where(x => x.VehicleId == vehicleOptions[index].Id).ToList();
        tripIds = trips.Select(x => x.Id).ToList();
        choices["trip"].ItemsSource = new[] { "Sem vínculo" }.Concat(trips.Select(TripLabel)).ToArray();
        choices["trip"].SelectedIndex = 0;
    }

    private static string TripLabel(Trip trip) => $"{trip.Plate} • {trip.StartedAt:dd/MM HH:mm} • {trip.Id.ToString()[..6]}";
    private void DebtLinks(Guid? currentId)
    {
        var linkedIds = store.Data.Transactions.Where(x => x.Source == FleetStore.DebtInstallmentSource).Select(x => x.DebtId).ToHashSet();
        var debts = store.Data.Debts.Where(x => linkedIds.Contains(x.Id)).ToList();
        debtIds = debts.Select(x => x.Id).ToList();
        var labels = debts.Select(x => x.Description).ToList();
        if (currentId is Guid id && !debtIds.Contains(id))
        {
            debtIds.Add(id);
            labels.Add($"Dívida vinculada • {id.ToString()[..6]}");
        }
        Choice("debt", "Vincular à dívida (opcional)", ["Sem vínculo", .. labels]);
        choices["debt"].SelectedIndex = currentId.HasValue ? debtIds.IndexOf(currentId.Value) + 1 : 0;
    }
    private void ReloadCategories()
    {
        var type = Selected("type");
        var current = IntegratedMovement ? editing as Transaction : null;
        categoryOptions = store.Data.Categories.Where(c => c.Type == type && (c.Active || c.Id == current?.CategoryId)).ToList();
        if (current is { CategoryId: Guid id } && (current.Amount < 0 ? "Saída" : "Entrada") == type &&
            categoryOptions.All(x => x.Id != id))
            categoryOptions.Add(new(id, current.Category, type, false));
        choices["category"].ItemsSource = IntegratedMovement
            ? new[] { "Sem categoria" }.Concat(categoryOptions.Select(c => c.Title)).ToArray()
            : categoryOptions.Select(c => c.Title).ToArray();
        choices["category"].SelectedIndex = IntegratedMovement ? 0 : -1;
        UpdateCategoryChoice();
    }

    private void UpdateCategoryChoice()
    {
        var hasType = choices["type"].SelectedItem is "Entrada" or "Saída";
        var hasCategories = categoryOptions.Count > 0;
        var enabled = hasType && hasCategories;
        var picker = choices["category"];
        var button = choiceButtons["category"];
        picker.IsEnabled = enabled;
        button.BackgroundColor = enabled ? Color.FromArgb("#EDF5FF") : Color.FromArgb("#ECEFF3");
        button.BorderColor = enabled ? Color.FromArgb("#C5DCF4") : Line;
        button.TextColor = enabled ? Blue : Muted;
        if (!enabled || picker.SelectedIndex < 0 || IntegratedMovement && picker.SelectedIndex == 0)
            button.Text = !hasType ? "Selecione um tipo primeiro"
                : !hasCategories ? "Nenhuma categoria disponível" : "Selecione uma categoria  ▾";
    }
    private void DateField(string label) => fields.Add(Stack(Text(label, 13, bold: true), DateButton(date, label)));
    private void DueField()
    {
        fields.Add(Row(Text("Informar vencimento (opcional)", 13), hasDue));
        var box = DateButton(due, "Data de vencimento");
        box.IsVisible = hasDue.IsToggled;
        hasDue.Toggled += (_, e) => box.IsVisible = e.Value; fields.Add(box);
    }
    private void Receipt()
    {
        if (IntegratedMovement)
            fields.Add(Text("O comprovante é salvo no aparelho e enviado quando houver conexão.", 12, Muted));
        var status = Text(editing is Transaction { ReceiptPath: not null } ? "Comprovante já anexado" : "Sem comprovante (opcional)", 12, Muted);
        async Task Pick(bool camera)
        {
            try
            {
                FileResult? file;
                if (camera)
                {
                    if (!MediaPicker.Default.IsCaptureSupported) throw new ArgumentException("A câmera não está disponível neste dispositivo.");
                    file = await MediaPicker.Default.CapturePhotoAsync();
                }
                else file = await FilePicker.Default.PickAsync(new PickOptions
                {
                    FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                    {
                        [DevicePlatform.Android] = ["application/pdf", "image/jpeg", "image/png"],
                        [DevicePlatform.iOS] = ["com.adobe.pdf", "public.jpeg", "public.png"],
                        [DevicePlatform.WinUI] = [".pdf", ".jpg", ".jpeg", ".png"]
                    }),
                    PickerTitle = "Selecionar comprovante"
                });
                if (file is null) return;
                var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
                if (ext is not (".pdf" or ".jpg" or ".jpeg" or ".png")) throw new ArgumentException("Use um PDF ou imagem JPG/PNG.");
                using var stream = await file.OpenReadAsync(); using var memory = new MemoryStream();
                var buffer = new byte[8192]; int count;
                while ((count = await stream.ReadAsync(buffer)) > 0) { if (memory.Length + count > 10 * 1024 * 1024) throw new ArgumentException("O comprovante deve ter até 10 MB."); await memory.WriteAsync(buffer.AsMemory(0, count)); }
                receiptBytes = memory.ToArray(); receiptExtension = ext; status.Text = "Comprovante selecionado: " + file.FileName;
            }
            catch (Exception ex) { error.Text = "Não foi possível anexar: " + ex.Message; error.IsVisible = true; }
        }
        fields.Add(Button("Selecionar comprovante", async () => await Pick(false), true)); fields.Add(Button("Fotografar comprovante", async () => await Pick(true), true)); fields.Add(status);
    }
    private string Value(string key) => inputs[key].Text?.Trim() ?? "";
    private string Selected(string key) => choices[key].SelectedItem?.ToString() ?? "";
    private static readonly CultureInfo Brazilian = CultureInfo.GetCultureInfo("pt-BR");
    private static bool TryDecimal(string text, out decimal value)
    {
        value = 0;
        return Regex.IsMatch(text, @"^(?:[0-9]+|[0-9]{1,3}(?:\.[0-9]{3})+)(?:,[0-9]+)?$") &&
            decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, Brazilian, out value);
    }

    private decimal Amount(string key)
    {
        if (!TryDecimal(Value(key), out var n) || decimal.Round(n, 2) != n || n <= 0 || n > 999999999)
            throw new ArgumentException("Informe um valor positivo com até duas casas decimais, por exemplo 1.250,50.");
        return n;
    }
    private decimal Capacity()
    {
        if (!TryDecimal(Value("capacity"), out var capacity) || !ValidacaoVeiculo.CapacidadeValida(capacity))
            throw new ArgumentException("Informe uma capacidade positiva de até 999.999.999,999 toneladas, com no máximo três casas decimais.");
        return capacity;
    }

    private decimal FuelMeasurement(string field, Func<decimal, bool> valid, string message)
    {
        if (!TryDecimal(Value(field), out var value) || !valid(value))
            throw new ArgumentException(message);
        return value;
    }
    private int Integer(string key, int min, int max)
    { if (!int.TryParse(Value(key), out var n) || n < min || n > max) throw new ArgumentException($"Valor inválido: use um inteiro entre {min} e {max}."); return n; }
    private Guid? TripId => choices.TryGetValue("trip", out var picker) && picker.SelectedIndex > 0 ? tripIds[picker.SelectedIndex - 1] : null;
    private Debt ReadDebt() => new(Guid.NewGuid(), Value("description"), Integer("count", 1, 360), Amount("cost"),
        due.Date ?? throw new ArgumentException("Informe o primeiro vencimento."),
        categoryOptions[choices["category"].SelectedIndex].Id,
        string.IsNullOrWhiteSpace(Value("early")) ? null : Amount("early"));

    private async Task Save()
    {
        if (!save.IsEnabled) return;
        save.IsEnabled = false; save.Text = "Salvando...";
        error.IsVisible = false; string? createdReceipt = null;
        try
        {
            if (!allowed()) throw new ArgumentException("Acesso negado para este perfil.");
            View? missing = inputs.FirstOrDefault(p => !optional.Contains(p.Key) && string.IsNullOrWhiteSpace(p.Value.Text)).Value;
            missing ??= choices.FirstOrDefault(p => p.Value.SelectedIndex < 0).Value;
            if (missing is not null)
            {
                missing.Focus();
                throw new ArgumentException($"Preencha o campo obrigatório: {SemanticProperties.GetDescription(missing)}.");
            }
            if (!store.IsDemo && kind is "category" or "payment" or "debt")
            {
                if (kind == "category")
                {
                    var category = editing as FinancialCategory;
                    await store.SaveCategoryAsync(new(category?.Id ?? Guid.NewGuid(), Value("title"),
                        Selected("type"), category?.Active ?? true), create: category is null);
                }
                else if (kind == "payment")
                {
                    var payment = editing as FormaPagamentoDto;
                    await store.SavePaymentAsync(new(payment?.Id ?? Guid.NewGuid(), Value("title"),
                        payment?.Ativo ?? true), create: payment is null);
                }
                else
                {
                    var index = choices["payment"].SelectedIndex;
                    await store.CreateDebtAsync(ReadDebt(), index > 0 ? paymentOptions[index - 1].Id : null);
                }

                refresh();
                await Navigation.PopModalAsync();
                return;
            }
            var day = date.Date ?? throw new ArgumentException("Informe a data.");
            var today = IntegratedMovement || (!store.IsDemo && kind is "maintenance" or "fuel")
                ? ValidacaoFinanceira.DataLocal(DateTime.UtcNow).ToDateTime(TimeOnly.MinValue) : DateTime.Today;
            if (day > today) throw new ArgumentException("A data de realização/pagamento não pode estar no futuro.");
            DateTime? dueDate = hasDue.IsToggled ? due.Date ?? throw new ArgumentException("Informe o vencimento.") : null;
            Action<FleetData> change;
            switch (kind)
            {
                case "vehicle":
                    var plate = ValidacaoVeiculo.NormalizarPlaca(Value("plate")) ??
                        throw new ArgumentException("Use uma placa válida: ABC-1234 ou ABC-1D23.");
                    var originalVehicle = editing as Vehicle;
                    var vehicle = new Vehicle(plate, Value("model"), Integer("year", 1900, DateTime.UtcNow.Year + 1),
                        Integer("mileage", 0, int.MaxValue), Selected("status"))
                    {
                        Id = originalVehicle?.Id ?? Guid.NewGuid(), Brand = Value("brand"), CapacityTons = Capacity()
                    };
                    if (!store.IsDemo)
                    {
                        await store.SaveVehicleAsync(vehicle, originalVehicle);
                        refresh();
                        await Navigation.PopModalAsync();
                        return;
                    }
                    change = d => { if (d.Vehicles.Any(v => v.Plate == plate)) throw new ArgumentException("Esta placa já está cadastrada."); d.Vehicles.Add(vehicle); }; break;
                case "maintenance":
                    var maintenance = new Maintenance(Selected("plate"), Value("description"), day, Amount("cost"), "Pendente") { PaymentStatus = Selected("paymentStatus"), PaymentMethod = Selected("payment"), DueDate = dueDate, PaidAt = Selected("paymentStatus") == "Pago/Recebido" ? day : null };
                    if (!store.IsDemo)
                    {
                        var selectedVehicle = vehicleOptions[choices["plate"].SelectedIndex];
                        var methodIndex = choices["payment"].SelectedIndex - 1;
                        await store.CreateMaintenanceAsync(maintenance, selectedVehicle.Id,
                            methodIndex >= 0 ? paymentOptions[methodIndex].Id : null);
                        refresh();
                        await Navigation.PopModalAsync();
                        return;
                    }
                    change = d => { var v = d.Vehicles.Single(v => v.Plate == maintenance.Plate); if (v.Status == "Em viagem") throw new ArgumentException("Conclua a viagem antes de abrir uma manutenção."); d.Maintenances.Add(maintenance); d.Vehicles[d.Vehicles.IndexOf(v)] = v with { Status = "Em manutenção" }; }; break;
                case "fuel":
                    if (!store.IsDemo)
                    {
                        var selectedVehicle = vehicleOptions[choices["plate"].SelectedIndex];
                        var quantity = FuelMeasurement("liters", ValidacaoAbastecimento.QuantidadeValida,
                            "Informe uma quantidade positiva com até três casas decimais.");
                        var value = FuelMeasurement("cost", ValidacaoFinanceira.ValorMonetarioPositivo,
                            "Informe um valor positivo com até duas casas decimais.");
                        await store.CreateFuelAsync(new CriarAbastecimentoCommand(selectedVehicle.Id,
                            Enum.Parse<TipoCombustivel>(Selected("fuel"), ignoreCase: true), quantity, value,
                            DateOnly.FromDateTime(day), TripId, Guid.NewGuid()));
                        refresh();
                        await Navigation.PopModalAsync();
                        return;
                    }
                    var fuel = new Refueling(Selected("plate"), Selected("fuel"), Amount("liters"), Amount("cost"), day) { TripId = TripId };
                    change = d => { if (fuel.TripId is Guid id && d.Trips.Single(t => t.Id == id).Plate != fuel.Plate) throw new ArgumentException("A viagem deve pertencer ao veículo selecionado."); d.Refuelings.Add(fuel); }; break;
                case "transaction":
                    var categoryIndex = choices["category"].SelectedIndex - (IntegratedMovement ? 1 : 0);
                    var cat = categoryIndex >= 0 ? categoryOptions[categoryIndex] : null;
                    var paymentIndex = choices["payment"].SelectedIndex - 1;
                    var payment = IntegratedMovement && paymentIndex >= 0 ? paymentOptions[paymentIndex] : null;
                    if (IntegratedMovement && (cat is null || payment is null))
                        throw new ArgumentException("Selecione a categoria e a forma de pagamento.");
                    var debtIndex = IntegratedMovement ? choices["debt"].SelectedIndex - 1 : -1;
                    var transaction = new Transaction(Value("description"), cat?.Title ?? "Sem categoria", Amount("cost") * (Selected("type") == "Saída" ? -1 : 1), editing is Transaction old ? old.Date : today)
                    { Id = editing is Transaction existing ? existing.Id : Guid.NewGuid(), CategoryId = cat?.Id, PaymentMethod = IntegratedMovement ? payment?.Nome ?? "Não informado" : Selected("payment"), PaymentMethodId = payment?.Id, Status = Selected("paymentStatus"), DueDate = dueDate, PaidAt = Selected("paymentStatus") == "Pago/Recebido" ? day : null, TripId = TripId, CreatedAt = editing is Transaction original ? original.CreatedAt : DateTime.UtcNow, UpdatedAt = editing is null ? null : DateTime.UtcNow, DebtId = IntegratedMovement ? debtIndex >= 0 ? debtIds[debtIndex] : null : (editing as Transaction)?.DebtId, ReceiptPath = receiptPath };
                    if (receiptBytes is not null)
                    {
                        var folder = store.ReceiptDirectory; Directory.CreateDirectory(folder);
                        createdReceipt = Path.Combine(folder, Guid.NewGuid() + receiptExtension); await File.WriteAllBytesAsync(createdReceipt, receiptBytes);
                        transaction = transaction with { ReceiptPath = createdReceipt };
                    }
                    if (IntegratedMovement)
                    {
                        await store.SaveMovementAsync(transaction, create: editing is null);
                        createdReceipt = null;
                        refresh();
                        await Navigation.PopModalAsync();
                        return;
                    }
                    change = d => { if (editing is Transaction tx) { var index = d.Transactions.FindIndex(x => x.Id == tx.Id); if (index < 0) throw new ArgumentException("Registro não encontrado."); d.Transactions[index] = transaction; } else d.Transactions.Add(transaction); }; break;
                case "route":
                    var origin = ValidacaoRota.NormalizarLocal(Value("origin"));
                    var destination = ValidacaoRota.NormalizarLocal(Value("destination"));
                    if (ValidacaoRota.MesmoLocal(origin, destination))
                        throw new ArgumentException("Origem e destino devem ser diferentes.");
                    if (!TryDecimal(Value("km"), out var distance) || !ValidacaoRota.DistanciaValida(distance) || decimal.Round(distance, 2) != distance)
                        throw new ArgumentException("Informe uma distância positiva de até 999.999.999,99 km, com no máximo duas casas decimais.");
                    var route = new RoutePlan((editing as RoutePlan)?.Id ?? Guid.NewGuid(), origin, destination, distance);
                    if (!store.IsDemo)
                    {
                        await store.SaveRouteAsync(route, create: editing is null);
                        refresh();
                        await Navigation.PopModalAsync();
                        return;
                    }
                    change = d => d.Routes.Add(route);
                    break;
                case "trip":
                    if (tripOptions is not null)
                    {
                        var command = new AbrirViagemCommand(tripOptions.Veiculos[choices["plate"].SelectedIndex].Id,
                            tripOptions.Rotas[choices["route"].SelectedIndex].Id,
                            tripOptions.Motoristas[choices["driver"].SelectedIndex].Id, Integer("mileage", 0, int.MaxValue),
                            Guid.NewGuid(), DateTimeOffset.UtcNow);
                        await store.OpenTripAsync(command, managesFleet);
                        refresh();
                        await Navigation.PopModalAsync();
                        return;
                    }
                    var trip = new Trip(Guid.NewGuid(), Selected("plate"), routeOptions[choices["route"].SelectedIndex].Id, driverOptions[choices["driver"].SelectedIndex].Id, Integer("mileage", 0, int.MaxValue), DateTime.Now);
                    change = d => FleetStore.AddTrip(d, trip); break;
                case "debt":
                    var debt = ReadDebt();
                    change = d => FleetStore.AddDebt(d, debt, Selected("payment")); break;
                case "category":
                    var category = new FinancialCategory(editing is FinancialCategory prev ? prev.Id : Guid.NewGuid(), Value("title"), Selected("type"), editing is FinancialCategory previous ? previous.Active : true);
                    change = d => { if (d.Categories.Any(c => c.Id != category.Id && c.Title.Equals(category.Title, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("Categoria já cadastrada."); if (editing is FinancialCategory oldCategory) { if (oldCategory.Type != category.Type && d.Transactions.Any(t => t.CategoryId == category.Id)) throw new ArgumentException("Não altere o tipo de uma categoria já utilizada."); d.Categories[d.Categories.FindIndex(c => c.Id == category.Id)] = category; } else d.Categories.Add(category); }; break;
                case "payment": change = d => { if (d.PaymentMethods.Contains(Value("title"), StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("Forma já cadastrada."); d.PaymentMethods.Add(Value("title")); }; break;
                case "company": change = d => d.CompanyName = Value("name"); break;
                default: change = d => d.UserName = Value("name"); break;
            }
            save.IsEnabled = false; save.Text = "Salvando...";
            await store.CommitAsync(change, kind);
            createdReceipt = null;
            refresh(); await DisplayAlertAsync("Salvo", "Registro salvo neste dispositivo. A API de sincronização ainda não está disponível.", "OK"); await Navigation.PopModalAsync();
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or SQLite.SQLiteException or UnauthorizedAccessException or InvalidOperationException)
        { error.Text = ex is ArgumentException ? ex.Message : "Não foi possível salvar. Verifique os dados e o armazenamento e tente novamente."; error.IsVisible = true; }
        finally { save.IsEnabled = true; save.Text = "Salvar"; if (createdReceipt is not null) { try { File.Delete(createdReceipt); } catch (IOException) { } catch (UnauthorizedAccessException) { } } }
    }
}
