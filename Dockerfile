# syntax=docker/dockerfile:1
#
# Image de l'API CliniRdv, en deux étapes :
#   1. « construction » : SDK .NET complet, restaure et publie l'API (Release) ;
#   2. « execution »    : runtime ASP.NET seul, image « chiseled » Ubuntu (sans shell ni gestionnaire de paquets),
#                         utilisateur non root « app » (UID 1654). « -extra » ajoute ICU et tzdata (fuseau Africa/Abidjan).
# Versions épinglées. global.json (SDK 10.0.116, rollForward latestFeature) accepte le SDK 10.0.405 de l'image.
#
#   docker build -t clinirdv-api .
#   docker run --rm clinirdv-api migrer                 # applique les migrations puis s'arrête
#   docker run -p 8080:8080 --env-file … clinirdv-api   # service web (port 8080)

FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble AS construction
WORKDIR /src

# Restauration d'abord, à partir des seuls fichiers de projet : cette couche reste en cache tant qu'ils ne changent pas.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/CliniRdv.Domaine/CliniRdv.Domaine.csproj src/CliniRdv.Domaine/
COPY src/CliniRdv.Infrastructure/CliniRdv.Infrastructure.csproj src/CliniRdv.Infrastructure/
COPY src/CliniRdv.Api/CliniRdv.Api.csproj src/CliniRdv.Api/
RUN dotnet restore src/CliniRdv.Api/CliniRdv.Api.csproj

COPY src/ src/
# Les avertissements restent bloquants en local (dotnet build) ; ici, un nouvel analyseur du SDK de l'image ne doit
# pas empêcher un déploiement.
RUN dotnet publish src/CliniRdv.Api/CliniRdv.Api.csproj -c Release -o /app --no-restore \
      -p:UseAppHost=false -p:TreatWarningsAsErrors=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled-extra AS execution
WORKDIR /app
COPY --from=construction /app ./
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_gcServer=0
EXPOSE 8080
# L'image n'a ni shell ni curl : l'API sait vérifier sa propre santé (GET /sante en local).
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 CMD ["dotnet", "CliniRdv.Api.dll", "sante"]
ENTRYPOINT ["dotnet", "CliniRdv.Api.dll"]
