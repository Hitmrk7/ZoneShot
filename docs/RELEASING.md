# Publier une version

La compilation et l'empaquetage s'appuient sur .NET 10 et Velopack 1.2.161. Le package est `Hitmrk7.ZoneShot`, canal `win`, architecture `win-x64`.

## Avant de publier

1. Mettre à jour la version dans `ZoneShot.csproj`, la valeur par défaut de `tools/package.ps1` et `CHANGELOG.md`.
2. Compiler et exécuter les contrôles sur Windows.
3. Vérifier le fonctionnement de la capture sur les configurations visées, notamment en jeu.
4. Vérifier que le README décrit les fonctions et limites de la version.

```powershell
dotnet build -c Release
dotnet run -c Release --project tests/ZoneShot.Checks.csproj
./tools/package.ps1 -Version 0.3.1
```

## Publication automatique

Le dépôt utilise des runners Windows standard de GitHub Actions. Le workflow Build compile les changements et exécute les contrôles. Le workflow Release s'exécute sur un tag `v*`, ou manuellement avec une version explicite.

```powershell
git tag v0.3.1
git push origin v0.3.1
```

Le workflow crée une version GitHub publique comprenant l'installateur, l'archive portable, le package complet et le flux `releases.win.json`. L'application interroge ce dépôt sans jeton embarqué. Le jeton temporaire de publication reste dans GitHub Actions et n'est jamais intégré au logiciel.

Ne pas écraser une version déjà distribuée : publier une nouvelle version supérieure. Pour tester sans exposer une version aux utilisateurs stables, utiliser un identifiant de package de validation et un dossier de flux local.

## Données conservées

Velopack remplace le code dans le dossier d'installation. Les réglages et journaux sont stockés dans `%APPDATA%\ZoneShot`, les captures dans leur dossier dédié : ils ne font pas partie du package de mise à jour. Le démarrage automatique utilise une entrée Windows pour l'utilisateur courant ; l'application l'enlève lors de sa désinstallation.

Le téléchargement automatique ne redémarre pas ZoneShot. L'utilisateur applique la version avec le bouton prévu dans Réglages, après fermeture de l'atelier. Le démarrage Windows reste optionnel.

## Signature

La distribution initiale est non signée. Une signature Authenticode peut être ajoutée ultérieurement au processus Velopack. Les certificats, clés et identifiants de signature doivent rester hors du dépôt et être fournis via des secrets dédiés.
