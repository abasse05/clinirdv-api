using CliniRdv.Api.Audit;
using CliniRdv.Api.Auth;
using CliniRdv.Api.Comptes;
using CliniRdv.Api.Demarrage;
using CliniRdv.Api.Http;
using CliniRdv.Api.Medecins;
using CliniRdv.Api.Patients;
using CliniRdv.Api.RendezVous;
using CliniRdv.Api.Sante;
using CliniRdv.Api.Statistiques;
using CliniRdv.Infrastructure;

// Commande « sante » : avant même de construire l'hôte (healthcheck Docker, léger).
if (args is ["sante", ..]) return await Commandes.VerifierSanteAsync();

var builder = WebApplication.CreateBuilder(args);

// Configuration lue, dans l'ordre (la dernière l'emporte) : appsettings.json, appsettings.{Environnement}.json,
// user-secrets (Development seulement), variables d'environnement (« Jwt__CleSignature » = « Jwt:CleSignature »).
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;                    // pas d'en-tête Server
    kestrel.Limits.MaxRequestBodySize = 1024 * 1024;    // 1 Mio : l'API ne reçoit que de petits JSON
});

// Injection de dépendances : chaque couche enregistre ses services.
builder.Services.AjouterInfrastructure(builder.Configuration);
builder.Services.AjouterConventionsHttp(builder.Configuration);
builder.Services.AjouterAuthentificationJwt();

var app = builder.Build();

// Commande « migrer » : applique les migrations puis s'arrête, sans démarrer le serveur web.
if (args is ["migrer", ..]) return await Commandes.MigrerAsync(app);

// Commande « reinitialiser-demo [--forcer] » : recale les RDV de démonstration sur la semaine courante, puis s'arrête.
if (args is ["reinitialiser-demo", .. var options]) return await Commandes.ReinitialiserDemoAsync(app, options.Contains("--forcer"));

await Commandes.PreparerAsync(app);

// Pipeline de middlewares : chaque requête les traverse dans cet ordre (et la réponse en sens inverse).
app.UseExceptionHandler();                  // exceptions → ProblemDetails 500 (ou 400/413)
app.UseStatusCodePages();                   // 404, 405… sans corps → ProblemDetails
app.UseMiddleware<EnTetesSecurite>();       // nosniff, no-store, CSP, Referrer-Policy
if (!app.Environment.IsDevelopment()) app.UseHsts(); // seulement sur les requêtes HTTPS
app.UseMiddleware<ProtectionBff>();         // clé du BFF, avant tout routage (sauf /sante)
app.UseRouting();
app.UseRateLimiter();                       // limite par IP (politique posée sur la route de connexion)
app.UseAuthentication();                    // lit et vérifie le JWT
app.UseAuthorization();                     // applique les politiques (401, 403)

app.MapperSante();
app.MapperAuth();
app.MapperMedecins();
app.MapperComptes();
app.MapperPatients();
app.MapperRendezVous();
app.MapperStatistiques();
app.MapperAudit();

await app.RunAsync();
return 0;

/// <summary>Rendu visible pour <c>WebApplicationFactory&lt;Program&gt;</c> (tests d'intégration).</summary>
public partial class Program;
