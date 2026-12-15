=== Bots pour la pesée ===

dotnet run --project tools/FrenchOpen.Bot.WeighIn -- --url http://localhost:5000 --station 1 --interval 1200 --overweight 5 --absent 5



=== Bots récupérateurs ===

dotnet run --project tools/FrenchOpen.Bot.Collector -- --url http://localhost:5000 --interval 1200



=== Bots pour les tables ===

dotnet run --project tools/FrenchOpen.Bot.Table -- --url http://localhost:5000 --tatami 0 --interval 1800