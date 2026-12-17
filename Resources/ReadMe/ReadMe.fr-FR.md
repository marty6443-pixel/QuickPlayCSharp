# Guide d’utilisation de GamePowerCenter (GPC)

## Présentation

GamePowerCenter (GPC), inspiré de QuickPlay, est une plateforme de collection et de gestion de jeux. Elle permet d’organiser les jeux Windows et ceux de différents émulateurs, avec des informations textuelles et des images pour chaque jeu. GPC vise à prendre en charge la plupart des jeux Windows et émulés. Il ne fournit aucun jeu, émulateur ou logiciel protégé par le droit d’auteur : ces fichiers doivent être obtenus par l’utilisateur.

---

# 1. Interface utilisateur

La fenêtre principale comprend la barre de commandes supérieure, la zone de contenu centrale et la barre d’état inférieure.

## 1.1 Barre de commandes

- **Lancer le jeu :** clic gauche pour lancer le jeu sélectionné avec l’émulateur par défaut ; clic droit pour choisir parmi les émulateurs disponibles.
- **Scanner les ROM :** analyse les fichiers du jeu après la configuration de la plateforme.
- **Recherche par mot-clé :** saisissez un terme et choisissez l’une des cinq portées de recherche.
- **Mode édition :** activez-le avant de modifier les informations textuelles. **Verrouiller les données** enregistre les modifications ; **Abandonner** les annule.
- **Effacer :** supprime toutes les données de la plateforme sélectionnée. Cette opération est irréversible après confirmation ; effectuez une sauvegarde.
- **Paramètres et gestion du système :** accès aux réglages et outils de gestion de GPC.
- **Changer de mode :** le mode par défaut est **Mode données** ; **Mode cartes** est également disponible.
- **Aide :** descriptions des fonctions, informations de configuration et statistiques de collection.

## 1.2 Zone de contenu centrale

À gauche se trouve l’arborescence des plateformes, au centre le tableau des informations du jeu et à droite les images réparties en onglets. Le **Mode cartes** affiche des cartes avec un texte succinct et des miniatures, en réunissant les zones centrale et droite. En Full HD (FHD), une page peut afficher jusqu’à 6 × 3, soit 18 cartes.

### Arborescence par défaut

- **Favoris :** ajoutez les jeux préférés ou fréquemment utilisés pour y accéder rapidement.
- **Tous les jeux :** regroupe les jeux d’arcade, de consoles de salon, de consoles portables et de PC.
- **Arcade :** principalement destiné à MAME et MAME Softlist. Les anciens émulateurs Zinc, FinalBurn et Raine sont plutôt à placer dans **Console de salon**.
- **Console de salon :** organise les jeux de systèmes tels que NES et Super Nintendo.
- **Console portable :** organise les jeux tels que Game Boy.
- **PC :** organise les jeux DOS émulés et Windows. Les raccourcis sont pris en charge ; les jeux Steam et Epic peuvent donc être ajoutés.
- **Séries :** créez vos propres séries, par exemple Final Fantasy, Dragon Quest ou Castlevania. Un jeu ne peut appartenir qu’à une seule série.

## 1.3 Barre d’état

La sélection d’une plateforme affiche des informations telles que le nombre de jeux. Les opérations affichent également leurs messages d’état.

---

# 2. Prise en main

## 2.1 Ajouter une plateforme

Faites un clic droit sur **Arcade**, **Console de salon**, **Console portable** ou **PC**, puis choisissez **Ajouter une plateforme**. Indiquez le nom, le dossier d’analyse par défaut et l’extension par défaut (par exemple `.zip`).

Placez les icônes personnalisées dans `icons\platforms` sous le dossier GPC, puis cliquez sur **Mettre à jour** pour les rendre disponibles. **Nom de plateforme pour la recherche d’images en ligne** sert à rechercher des images de plateforme via LaunchBox. Cliquez sur **Enregistrer**.

## 2.2 Ajouter un émulateur

Faites un clic droit sur la plateforme, choisissez **Configurer les émulateurs**, puis **Ajouter un émulateur**. Renseignez le nom, le chemin de l’exécutable et les paramètres de lancement par défaut. Vous pouvez réorganiser plusieurs émulateurs.

## 2.3 Définir les dossiers d’images et de manuels (conseillé, facultatif)

Dans le menu contextuel de la plateforme, choisissez **Configurer les emplacements des images et des manuels**. Définissez les dossiers pour chaque type d’image et celui des manuels. Vous pouvez aussi définir une image représentative et une description de la plateforme ; elles s’affichent à droite lorsqu’aucun jeu n’est sélectionné.

## 2.4 Scanner les ROM

Après la configuration de la plateforme et de l’émulateur, cliquez sur **Scanner les ROM** et choisissez le mode automatique ou manuel. Les jeux absents de la liste sont ajoutés après l’analyse.

## 2.5 Modifier les données d’un jeu

Cliquez sur **Modifier les données**. Il est conseillé d’ajouter d’abord les types et langues nécessaires dans **Gestion des types de jeux** et **Gestion des langues de jeux**, sous **Paramètres et gestion du système**. Cliquez sur **Verrouiller les données** à la fin.

## 2.6 Ajouter des images

1. **Manuellement :** donnez à l’image le même nom que le fichier du jeu et placez-la dans le dossier configuré.
2. **Glisser-déposer :** déposez l’image dans la zone d’images à droite.
3. **Recherche en ligne :** utilisez la recherche d’images en ligne de GPC.

Une seule image est affichée par jeu et par catégorie d’image.

## 2.7 Ajouter un manuel

Glissez le manuel PDF du jeu dans la zone d’images à droite. GPC crée automatiquement une image de sa page de couverture.

---

# 3. Remarques importantes

- **Différences de configuration entre MAME, Raine, FBNeo et Softlist :** La création et la configuration de ces modules diffèrent de celles des autres plateformes. Les types d’images par défaut ne sont pas non plus entièrement identiques. Suivez la procédure propre à chaque module.
- **Création des bases de données MAME, Raine et FBNeo :** Avant de scanner les ROM, exécutez **Analyser les données de base** pour créer la base de données. Configurez l’exécutable principal et utilisez le fichier XML généré par cet exécutable. Lors de l’analyse de MAME, deux sources de données peuvent rester vides si elles sont introuvables ; les informations de genre et de langue des jeux ne seront alors pas disponibles. Vous pouvez enfin ajouter un fichier LST contenant d’autres titres traduits pour récupérer les traductions.
- **Informations externes pour MAME, Raine et FBNeo :** Vous pouvez configurer `mameinfo.dat` (réservé à MAME), `history.xml` et `command.dat`. Si l’un de ces fichiers contient des informations sur le jeu sélectionné, elles s’affichent dans le panneau d’images à droite.
- **Configuration de Softlist :** Le premier niveau de Softlist crée uniquement des catégories de jeux. Ouvrez une catégorie et créez une plateforme avant de lancer le scan. Avant de configurer la plateforme, placez les fichiers XML correspondants dans le dossier `hash` du répertoire MAME. Softlist prend également en charge l’analyse automatique, la création de la structure des plateformes et le scan de toutes les ROM. Ouvrez **Analyser et scanner Softlist**, puis suivez les étapes **Analyser → Créer la structure des plateformes → Scanner automatiquement les ROM**.
- **Images disque et outils externes :** Si un jeu nécessite une image disque, configurez son chargement dans les paramètres de l’émulateur. GPC permet également de démonter l’image à la fermeture du jeu et de choisir si un logiciel de conversion de joystick en clavier doit être utilisé.
- **Modification groupée des données de jeu :** Sélectionnez plusieurs jeux, puis faites un clic droit pour modifier en lot le genre, la langue, la société, le statut 18+, l’émulateur d’exécution, le type de support, le statut terminé et la série classique.
- **Importer des données QuickPlay :** Importez les fichiers INI exportés par QuickPlay afin de réutiliser les données textuelles existantes sans les saisir à nouveau.
- **Changer le nom d’une plateforme :** Exportez d’abord la plateforme dans un fichier ZIP. Dans l’arborescence par défaut, faites un clic droit et sélectionnez ce ZIP, puis saisissez le nouveau nom pour créer une plateforme au contenu identique. Vérifiez son bon fonctionnement avant de supprimer l’ancienne plateforme.
- **Gestion des champs de données de jeu :** Dans **Paramètres et gestion du système → Gestion des éléments du mode Données**, configurez l’affichage, le masquage et l’ordre des champs.
- **Données de base de la plateforme :** GPC accorde de l’importance aux données personnalisées par l’utilisateur. Exécutez régulièrement **Créer les données de base de la plateforme**, ou acceptez leur création lors d’une sauvegarde. Les données personnalisées pourront ainsi être restaurées automatiquement lors de la création de la structure Softlist ou du scan des ROM.
- **Sauvegarde et restauration :** GPC propose des fonctions de sauvegarde et de restauration. Effectuez régulièrement des sauvegardes afin d’éviter la perte de votre collection à la suite d’erreurs ou d’incidents inattendus.

---

# 4. Fonctions spéciales

## 4.1 Multilingue

GPC prend en charge le chinois traditionnel et simplifié, l’anglais, le japonais, le coréen, le français, l’allemand, l’espagnol, le portugais et l’italien. Changez la langue dans **Paramètres et gestion du système → Langue de l’interface**, puis redémarrez GPC.

## 4.2 Groupes

Dans le Mode données, sélectionnez au moins deux jeux pour les regrouper. Cette fonction convient aux jeux possédant plusieurs fichiers ou versions linguistiques. MAME et Softlist peuvent aussi créer automatiquement des groupes après le scan. Seul le conteneur est affiché par défaut ; choisissez **Développer le groupe** pour voir les jeux.

## 4.3 Copie rapide de texte

Sans passer en mode édition, maintenez `Alt` et faites un clic droit sur un texte de la liste en Mode données. Pour un chemin de fichier, seul le nom du fichier est copié, sans le chemin complet.

## 4.4 Inverser le titre et la traduction

L’anglais est conseillé comme titre pour faciliter la recherche d’informations et d’images en ligne. Saisissez les autres noms dans le champ **Traduction**.

1. **Inversion selon la langue du jeu :** inverse automatiquement l’affichage lorsque la langue du jeu diffère de la langue cible définie dans **Gestion des noms de jeux et paramètres IA**.
2. **Inversion forcée :** inverse l’affichage indépendamment de la langue du jeu.

## 4.5 Traduction IA des titres

GPC peut traduire automatiquement les titres. Si la langue du jeu diffère de la langue cible, faites un clic droit sur le jeu et choisissez **Rechercher une traduction**. Configurez un modèle et une clé API pour Gemini, Groq ou OpenRouter ; un seul service suffit. La langue cible dépend de la langue du jeu indiquée dans la liste. Les clés API sont chiffrées avec Windows DPAPI et ne sont pas enregistrées en texte brut.

## 4.6 Capture d’écran du jeu

Pendant le jeu, appuyez sur `Ctrl + Alt + C`. GPC ouvre l’image avec la visionneuse définie dans **Paramètres des applications d’images et de manuels**. Vous pouvez enregistrer directement dans le dossier Title ou Screenshot du jeu ; cette option ne prend pas en charge les archives d’images ZIP.

## 4.7 Traduction de capture d’écran

Appuyez sur `Ctrl + Alt + T`. La langue du jeu doit différer de la langue cible et un modèle Gemini avec une clé API doit être configuré. La fenêtre de configuration de la plateforme permet de définir la taille de référence du texte traduit.

## 4.8 Temps de jeu

GPC mesure et enregistre automatiquement le temps lorsque le jeu est lancé depuis GPC. Le temps d’un groupe correspond à la somme des temps de tous ses jeux.

## 4.9 Suivi des jeux lancés par plusieurs processus

Certains émulateurs et jeux Windows démarrent d’abord un lanceur différent du processus ou de la fenêtre du jeu réel. Le suivi, les captures et les statistiques de temps peuvent alors être affectés. Dans le Gestionnaire des tâches Windows, repérez le nom de la véritable fenêtre du jeu et notez une partie distinctive.

**Jeux émulés :** dans les paramètres de l’émulateur, activez **L’exécutable de l’émulateur est un lanceur**, renseignez **Nom réel de la fenêtre de l’émulateur**, puis enregistrez.

**Jeux Windows :** ajoutez `WndName="{nom de fenêtre}"` dans le champ de notes du jeu.

## 4.10 Forcer l’affichage de l’interface

Si le suivi est mal configuré ou si le système rencontre une anomalie, la fenêtre GPC peut ne pas réapparaître après la fermeture du jeu. Faites un clic droit sur l’icône GPC dans la zone de notification Windows et choisissez **Forcer l’affichage de l’interface**. Si cette fonction est utilisée pendant le jeu, GPC ne pourra plus effectuer les captures, leur traduction ni le suivi du temps pour ce jeu.

## 4.11 Créer les données de base d’une plateforme

MAME et Softlist fournissent déjà des données de base, contrairement aux autres plateformes. Après modification des jeux, utilisez **Créer les données de base de la plateforme**. Après un effacement, un nouveau scan pourra restaurer les données, y compris les groupes.

## 4.12 Diagnostic de l’intégrité des données

Des erreurs peuvent s’accumuler lors de l’ajout, de la modification ou de la suppression de données. Cette fonction vérifie l’intégrité et tente de réparer certaines erreurs identifiables.

## 4.13 Rechercher des jeux similaires sur toutes les plateformes

Faites un clic droit sur un jeu et choisissez **Rechercher des jeux similaires sur toutes les plateformes**. GPC passe à **Tous les jeux** et recherche avec les mots-clés du jeu d’origine.

## 4.14 Retour à la plateforme d’origine

Dans **Tous les jeux**, faites un clic droit sur un jeu et choisissez **Retour à la plateforme XX** pour revenir à sa plateforme d’origine.

## 4.15 Statistiques

Les statistiques comprennent **Total** (collection entière), **Statistiques des images et manuels** (état de collecte par type) et **Top 10 du temps de jeu**.

## 4.16 Indicateur de complétude des images

Lorsque toutes les catégories d’images requises sont réunies, un cercle vert peut apparaître après le nom du fichier. Activez cette option dans **Paramètres des applications d’images et de manuels**. Les catégories non souhaitées, comme les jaquettes 3D ou les images promotionnelles, peuvent être exclues du calcul.

## 4.17 Type de média du jeu

Le champ **Type de média du jeu** propose quatre choix supplémentaires en plus de la valeur par défaut. Sélectionnez le type correspondant à votre collection. Ce choix influence les images affichées à droite en Mode données, l’indicateur de complétude et les statistiques associées.

---

## 4.18 Glisser-déposer

Lorsque vous faites glisser une image de jeu dans la zone d’images, GPC la renomme automatiquement selon le type d’image de la zone cible et la copie dans le dossier approprié. Lorsque vous faites glisser un manuel PDF, GPC renomme et copie le fichier dans le bon dossier, puis copie sa première page pour l’utiliser comme image de couverture. Si aucun jeu n’est sélectionné, une image déposée dans la zone est considérée comme une image de plateforme ou de série et placée dans la fenêtre de configuration pour confirmation.

## 4.19 Créer une description de plateforme avec l’IA

Lorsqu’aucun jeu n’est sélectionné, faites un clic droit dans la zone d’images et choisissez **Rechercher une description de plateforme (série)** pour créer une description de plateforme ou de série à l’aide de l’IA.

# 5. Retours et assistance

En cas de problème ou pour proposer une fonction ou une amélioration, ouvrez **Aide → Retours et assistance** et choisissez la rubrique appropriée. GPC étant principalement développé et maintenu par une personne, les réponses et corrections peuvent prendre du temps. Les utilisateurs expérimentés sont invités à participer aux discussions et à aider la communauté.

Merci pour votre soutien et vos retours sur GamePowerCenter !
