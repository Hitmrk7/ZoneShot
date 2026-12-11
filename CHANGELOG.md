# Historique des versions

## 0.3.4

- Captures avec le HDR activé : les écrans en HDR ne sont plus cramés ni délavés. ZoneShot relit l'image affichée en 16 bits (duplication du bureau, API officielle de Windows, rien n'est injecté dans le jeu) et la ramène en SDR selon la luminosité SDR réglée dans Windows : les tons normaux sont conservés, les hautes lumières adoucies au lieu d'être coupées. Les écrans sans HDR sont capturés comme avant ; en cas d'échec, la capture classique est conservée. Les couleurs plus vives que l'espace sRGB (fréquentes dans les jeux HDR) restent ramenées à la couleur sRGB la plus proche.
- Jeux qui bloquent le curseur au centre de l'écran (par exemple Monster Hunter Wilds) : le curseur ne reste plus figé pendant la sélection. ZoneShot détecte ce blocage et affiche son propre curseur, qui suit les mouvements réels de la souris. Sans blocage, rien ne change. Limite connue : un jeu qui lit directement la souris (entrée brute) peut encore bouger sa caméra pendant la sélection.
- Corrige une régression de la 0.3.3 : après la sélection, le jeu n'était plus réactivé lorsque Windows ne signalait aucune fenêtre au premier plan. Le retour est de nouveau demandé dans ce cas, tout en respectant une autre application devenue active.
- Le diagnostic local indique aussi le résultat de cette demande. Des tests reproduisent le cas de premier plan vide observé dans le diagnostic utilisateur.
- Le diagnostic relève aussi, pendant la sélection, chaque changement de premier plan, l'état physique du bouton gauche, la taille de la fenêtre d'origine et les messages d'activation ou de changement d'affichage reçus. Ces relevés restent locaux et n'envoient aucun message au jeu.
- Essai en jeu (LoL, plein écran) : le retour au jeu après la sélection fonctionne de nouveau.
- Le diagnostic montre que le bref passage par Windows en plein écran exclusif n'est pas causé par le clic : il survient dès l'affichage de la sélection, qui fait quitter au jeu son mode d'affichage exclusif. Une fenêtre Windows ordinaire ne peut pas s'afficher par-dessus ce mode sans ce changement ; ZoneShot n'injecte rien dans le jeu pour le contourner. Le mode plein écran sans bordure reste le mode recommandé, sans transition.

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
