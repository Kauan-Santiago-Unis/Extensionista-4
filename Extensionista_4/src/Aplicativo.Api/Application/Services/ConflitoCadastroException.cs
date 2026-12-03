namespace Aplicativo.Api.Application.Services;

internal sealed class ConflitoCadastroException(string mensagem, Exception? causa = null)
    : Exception(mensagem, causa);
