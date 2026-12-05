using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace TicketRush.BuildingBlocks.Email;

public static class EmailExtensions
{
    /// <summary>
    /// Registers <see cref="IEmailSender"/> as the SMTP sender, with the "Email" settings validated at startup.
    /// TryAdd: a host (or a test) that registered its own sender first keeps it.
    /// </summary>
    public static IServiceCollection AddEmail(this IServiceCollection services)
    {
        services.AddOptions<EmailOptions>()
            .BindConfiguration(EmailOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton<IEmailSender, SmtpEmailSender>();
        return services;
    }
}
