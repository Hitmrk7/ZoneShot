<p align="center"><img src="Assets/logo.png" width="72" alt="ZoneShot"></p>

# ZoneShot

**Capture une zone de ton écran, même en jeu.**

ZoneShot est un outil de capture pour Windows, conçu pour sélectionner une zone **par-dessus un jeu en plein écran sans bordure**. Il a été développé et testé en partie sur **League of Legends**, sur une configuration où les raccourcis habituels de capture de zone ne répondaient pas.

Appuie sur ton raccourci, sélectionne la zone à partager : l'image est enregistrée en PNG et copiée dans le presse-papiers. Une miniature permet ensuite de l'annoter ou de la glisser vers une autre application.

[**Télécharger pour Windows**](https://github.com/Hitmrk7/ZoneShot/releases/latest) · [Signaler un problème](https://github.com/Hitmrk7/ZoneShot/issues) · [Historique des versions](CHANGELOG.md)

![ZoneShot prêt à capturer une zone de l’écran](docs/images/zoneshot.png)

## Capturer en jeu

- **Capture de zone en jeu** : l'écran est figé avant la sélection pour choisir précisément la partie à conserver.
- **League of Legends en plein écran sans bordure** : fonctionnement validé sur la configuration de développement. Aucun accès à la mémoire du jeu, injection ou interception de DirectX : ZoneShot utilise les API Windows.
- **Deux écrans et bureau Windows** : trace une zone ou utilise la détection des fenêtres et des éléments au survol.
- **Sans quitter ton action** : la sélection, la miniature et la notification de texte sont conçues pour ne pas prendre le focus.
- **Écrans HDR** : les captures ne sont pas cramées ; l'image HDR est relue en 16 bits et ramenée en SDR selon la luminosité réglée dans Windows.
- **Jeux qui bloquent le curseur** (par exemple Monster Hunter Wilds) : la sélection affiche son propre curseur, qui suit la souris.

La compatibilité avec tous les jeux et leurs systèmes de protection n'est pas garantie. La capture fonctionne aussi sur LoL en mode **plein écran** (exclusif), mais avec un bref passage par Windows : dès que la sélection s'affiche, le jeu quitte son mode d'affichage exclusif, puis il y revient après la capture. Une fenêtre ordinaire ne peut pas s'afficher par-dessus ce mode sans ce changement, et ZoneShot n'injecte rien dans le jeu pour l'éviter. Pour une capture sans transition, utilise le mode **plein écran sans bordure**. ZoneShot est indépendant de Riot Games et n'est ni affilié ni approuvé par Riot Games.

## Un atelier pour préparer tes captures

| Outil | Usage |
| --- | --- |
| Flèche, rectangle, surligneur, texte et numéros | Expliquer un détail et guider le regard. |
| Stylo intelligent | Dessiner à la souris ; les traits, rectangles, cercles et triangles reconnus sont remis au propre au relâchement. Les carrés et rectangles sont redressés. |
| Masque opaque et pixellisation | Cacher une information avant de partager le PNG exporté. |
| Pipette | Prélever une couleur de l'image et copier son code HEX. |
| Recadrage | Conserver la partie utile. |
| Habillage | Ajouter un fond, des marges, des coins arrondis, une bordure intérieure et une ombre. |
| Formats et styles | Composer en carré, 16:9 ou portrait sans couper l'image ; enregistrer tes habillages préférés. |

L'atelier propose annuler/rétablir et un export à la résolution d'origine. Le fond ajouté agrandit la composition, sans réduire la capture source.

## Copier du texte, sans enregistrer d'image

Un raccourci distinct ouvre la sélection en mode texte. L'OCR intégré à Windows lit la zone, puis copie le texte en essayant de conserver les lignes, colonnes et retraits. Les langues disponibles dépendent de celles installées dans Windows. La reconnaissance peut se tromper, notamment sur les petits caractères.

## Installation

1. Ouvre la [dernière version](https://github.com/Hitmrk7/ZoneShot/releases/latest).
2. Télécharge **`Hitmrk7.ZoneShot-win-Setup.exe`** et lance-le.
3. Ouvre ZoneShot depuis le menu Démarrer et choisis tes raccourcis dans **Raccourcis**.

L'installateur inclut le runtime .NET : aucune installation séparée de .NET n'est nécessaire. Il installe ZoneShot pour ton compte Windows. Une archive portable est aussi disponible ; le démarrage automatique et les mises à jour intégrées sont destinés à la version installée.

**Configuration visée : Windows 11 x64.** Le projet cible les API de Windows 10 version 2004 et ultérieures, mais les essais en jeu ont été réalisés sous Windows 11. La première version distribuée n'est pas signée numériquement ; Windows peut afficher un avertissement d'éditeur inconnu.

Par défaut, les nouvelles captures sont enregistrées dans les données locales de l'application, pour éviter les demandes d'accès au dossier Images protégé par Windows. Les anciennes captures d'Images\ZoneShot restent visibles dans la galerie sans être déplacées. Tu peux choisir un autre dossier dans **Réglages** ; les restrictions de Windows s'appliquent alors à ce dossier.

## Au quotidien

- Choisis les raccourcis **Capture de zone** et **Copier le texte** dans l'application : ils sont indépendants et modifiables.
- Pendant la sélection : **glisser** pour tracer, **clic** pour la zone proposée, **molette** pour changer de zone, **Échap** ou clic droit pour annuler.
- Après une capture : utilise la miniature pour copier, éditer, ouvrir le dossier ou glisser l'image.
- Dans l'atelier : **1 à 9** pour les outils, **P** pour le stylo, **I** pour la pipette, **M** pour le masque ; **Ctrl+Z**, **Ctrl+Y**, **Ctrl+C** et **Ctrl+S**.
- Avec le stylo, maintiens **Alt au relâchement** pour conserver le tracé libre.
- L'horloge près de **Capturer** propose un retardateur de 3, 5 ou 10 secondes. Rouvrir ZoneShot annule l'attente.

## Démarrage et mises à jour

Dans **Réglages → Application**, active **Lancer avec Windows** pour retrouver ZoneShot près de l'horloge à l'ouverture de session.

Les mises à jour proviennent des versions publiées sur ce dépôt GitHub. Dans la version installée, ZoneShot peut les rechercher au lancement et toutes les six heures, puis les télécharger en arrière-plan. Le bouton **Redémarrer pour mettre à jour** applique la nouvelle version ; ferme d'abord l'atelier. Aucun redémarrage n'est déclenché automatiquement pendant ton travail. La recherche automatique peut être désactivée.

## Données et fonctionnement local

Les captures, le texte reconnu et les réglages restent sur ton ordinateur : ZoneShot ne les téléverse pas. Les recherches et téléchargements de mises à jour contactent GitHub. L'OCR est fourni par Windows.

- Réglages et journal d'erreurs : `%APPDATA%\ZoneShot`.
- Captures : `%LOCALAPPDATA%\ZoneShot\Captures`, ou dossier choisi dans l'application. Les anciennes images d'Images\ZoneShot restent accessibles dans la galerie.
- Installation : `%LOCALAPPDATA%\Hitmrk7.ZoneShot`.

## Compiler et contribuer

Prérequis : Windows et **SDK .NET 10**.

```powershell
git clone https://github.com/Hitmrk7/ZoneShot.git
cd ZoneShot
dotnet build -c Release
dotnet run -c Release --project tests/ZoneShot.Checks.csproj
```

Pour générer l'installateur autonome :

```powershell
./tools/package.ps1 -Version 0.3.4
```

Les fichiers distribuables sont générés dans `artifacts/releases`. Le workflow **Release** fabrique et publie l'installateur et le flux de mises à jour lorsqu'un tag `vX.Y.Z` est poussé. Voir [la procédure de publication](docs/RELEASING.md).

Pour signaler un problème de capture en jeu, indique la version de ZoneShot, la version de Windows, le jeu, son mode d'affichage et la disposition de tes écrans. Évite de joindre des captures contenant des informations personnelles.

## Licence

[MIT](LICENSE). Dépendances : voir [les mentions tierces](THIRD-PARTY-NOTICES.md).
