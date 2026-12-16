using Human360.Application.Auth;
using Human360.Application.Consents;
using Human360.Application.Elders;
using Human360.Application.Measurements;
using Microsoft.Extensions.DependencyInjection;

namespace Human360.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<GetMeasurementTypes>();
        services.AddScoped<GetElder>();
        services.AddScoped<CreateElder>();
        services.AddScoped<ListElders>();
        services.AddScoped<RenameElder>();
        services.AddSingleton<GetNotice>();
        services.AddScoped<RecordConsent>();
        services.AddScoped<ListConsents>();
        services.AddScoped<WithdrawConsent>();
        services.AddScoped<WithdrawAllConsents>();
        services.AddScoped<GetMeasurements>();
        services.AddScoped<GetMeasurement>();
        services.AddScoped<AddMeasurement>();

        // Sign-in. AuthOptions (with the code pepper) is registered by AddInfrastructure from configuration.
        services.AddSingleton<AuthCrypto>();
        services.AddSingleton<RequestThrottle>();
        services.AddScoped<RequestSignInCode>();
        services.AddScoped<VerifySignInCode>();
        services.AddScoped<RequestEmailSignInCode>();
        services.AddScoped<VerifyEmailSignInCode>();
        services.AddScoped<SignInWithGoogle>();
        services.AddScoped<UpdateProfile>();
        services.AddScoped<RefreshSession>();
        services.AddScoped<ValidateAccessToken>();
        services.AddScoped<SignOutSession>();
        services.AddScoped<GetMe>();
        services.AddScoped<PurgeAuthData>();
        return services;
    }
}
