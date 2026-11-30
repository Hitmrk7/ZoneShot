# Historique des versions

## 0.3.3

- La sélection traite directement les clics et le glisser, sans les appels automatiques de WinForms qui prennent puis relâchent la capture souris.
- La fermeture ne force plus le retour vers la fenêtre précédente si une autre application est devenue active.
- Un diagnostic local remplace le précédent à chaque sélection dans `%LOCALAPPDATA%\ZoneShot\capture-diagnostic.log` : étapes, état du premier plan et minimisation uniquement, sans images ni titres de fenêtres. Aucun envoi automatique. Il couvre aussi la seconde suivant la fermeture.
- La disparition du retour Windows en plein écran exclusif sur LoL reste à vérifier en jeu ; la version 0.3.2 n'a pas suffi lors du nouvel essai utilisateur.

## 0.3.2

- La fenêtre de sélection refuse explicitement l'activation au clic et évite le traitement souris natif susceptible de voler le focus au jeu. Le glisser de sélection reste disponible.
- Ce correctif vise le bref retour Windows signalé au clic en plein écran sur LoL ; son effet sur le plein écran exclusif reste à confirmer en jeu.

## 0.3.1

- Les captures sont enregistrées par défaut dans les données locales de l'application. ZoneShot ne teste plus l'écriture dans le dossier Images au démarrage, ce qui déclenchait les notifications de dossier protégé après installation.
- Les anciennes captures du dossier Images restent affichées dans la galerie, sans déplacement automatique.
- La lecture du dossier de capture ne crée plus de fichier de test. Un dossier personnalisé indisponible utilise le dossier local après échec d'une sauvegarde réelle.

## 0.3.0

Première version distribuée avec un installateur Windows.

- Capture d'une zone en jeu, notamment dans League of Legends en plein écran sans bordure.
- Détection des fenêtres et zones au survol, capture manuelle et copie de texte par OCR Windows.
- Atelier d'annotation avec stylo intelligent, masquage opaque et pipette.
- Habillage avec fonds, formats, bordure intérieure, styles enregistrés, marges, arrondis et ombre.
- Galerie, miniature flottante et retardateur de capture.
- Installation pour l'utilisateur, lancement optionnel avec Windows et mises à jour via GitHub Releases.
