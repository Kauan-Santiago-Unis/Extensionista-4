namespace Aplicativo.Mobile.Services;

// Presentation policy for the explicitly local demonstration, not server authorization.
public static class AccessPolicy
{
    public static readonly string[] Roles = ["Administrador", "Gestor de Frota", "Financeiro", "Operador/Motorista"];
    public static bool Can(string role, string action) => role == "Administrador" || action switch
    {
        "profile" => Roles.Contains(role),
        "finance" => role == "Financeiro",
        "fleet" or "trips" => role is "Gestor de Frota" or "Operador/Motorista",
        "manageFleet" or "logistics" => role == "Gestor de Frota",
        _ => false
    };
}

internal sealed class AccountAccess(string status, IEnumerable<string> modules, IEnumerable<string>? permissions = null)
{
    private readonly HashSet<string> grants = new(modules, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> capabilities = new(permissions ?? [], StringComparer.OrdinalIgnoreCase);

    public bool Can(string action) => status == "Ativo" && action switch
    {
        "dashboard" => grants.Contains("DASHBOARD"),
        "logisticsDashboard" => grants.Contains("DASHBOARD") && grants.Contains("FROTA") && grants.Contains("VIAGENS"),
        "finance" => grants.Contains("FINANCEIRO"),
        "category" => grants.Contains("CATEGORIAS_FINANCEIRAS"),
        "payment" => grants.Contains("FORMAS_PAGAMENTO"),
        "fleet" => capabilities.Contains("VEICULOS_LER"),
        "manageFleet" => capabilities.Contains("VEICULOS_GERENCIAR"),
        "logistics" => grants.Contains("FROTA"),
        "maintenance" => grants.Contains("MANUTENCAO"),
        "route" => grants.Contains("ROTAS"),
        "trips" => grants.Contains("VIAGENS"),
        "admin" => grants.Contains("ADMINISTRACAO"),
        "profile" => true,
        _ => false
    };

    public bool CanOpenTab(int index) => index switch
    {
        0 => Can("dashboard"),
        1 => Can("fleet"),
        2 => Can("maintenance"),
        3 => Can("manageFleet"),
        4 => Can("finance"),
        5 => Can("profile"),
        6 => Can("trips"),
        7 => Can("route"),
        8 => Can("category"),
        9 => Can("payment"),
        10 => Can("finance"),
        _ => false
    };

    public int StartTab => CanOpenTab(0) ? 0 : CanOpenTab(6) ? 6 : CanOpenTab(1) ? 1 : CanOpenTab(2) ? 2 : CanOpenTab(4) ? 4 : 5;
}
