namespace Aplicativo.Api.Services;

public sealed record ModuleSeed(string Code, string Name, string Description);

public static class AuthorizationCatalog
{
    public const string AdministratorGroupName = "Administrador";
    public const string Frota = "FROTA";
    public const string Manutencao = "MANUTENCAO";
    public const string Rotas = "ROTAS";
    public const string Viagens = "VIAGENS";
    public const string Financeiro = "FINANCEIRO";
    public const string CategoriasFinanceiras = "CATEGORIAS_FINANCEIRAS";
    public const string FormasPagamento = "FORMAS_PAGAMENTO";

    // Catálogo inicial explícito. Novos módulos devem ser adicionados por uma decisão própria,
    // e não liberados automaticamente para todos os grupos.
    public static IReadOnlyList<ModuleSeed> InitialModules { get; } =
    [
        new("DASHBOARD", "Dashboard", "Indicadores e visão geral"),
        new(Frota, "Frota", "Veículos e dados operacionais"),
        new(Manutencao, "Manutenção", "Manutenções da frota"),
        new(Viagens, "Viagens", "Abertura e acompanhamento de viagens"),
        new(Rotas, "Rotas", "Rotas planejadas"),
        new(Financeiro, "Financeiro", "Receitas, despesas e indicadores financeiros"),
        new(CategoriasFinanceiras, "Categorias financeiras", "Categorias de lançamentos"),
        new(FormasPagamento, "Formas de pagamento", "Formas de pagamento cadastradas"),
        new("USUARIOS", "Usuários", "Contas e aprovações de usuários"),
        new("ADMINISTRACAO", "Administração", "Configurações administrativas")
    ];

    public static IReadOnlySet<string> AdministratorModuleCodes { get; } =
        InitialModules.Select(x => x.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
}
