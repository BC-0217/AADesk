AADesk  |  v0.1.0-preview.57  |  Français

Bureau à distance et partage d'écran pour Windows

Version préliminaire. Connectez-vous uniquement à des ordinateurs dont vous êtes propriétaire ou pour lesquels vous disposez d'une autorisation explicite de contrôle.

Télécharger pour Windows  ·  AADesk.exe
https://github.com/BC-0217/AADesk/releases/download/v0.1.0-preview.57/AADesk.exe

Notes de mise à jour  ·  Vérifiez votre téléchargement
https://github.com/BC-0217/AADesk/releases/tag/v0.1.0-preview.57

Comparez le hachage SHA-256 de votre fichier téléchargé avec la liste des sommes de contrôle avant de l'exécuter.
Get-FileHash .\AADesk.exe -Algorithm SHA256
https://github.com/BC-0217/AADesk/releases/download/v0.1.0-preview.57/SHA256SUMS.txt

──────────────────────────────
Mise en route

Exécutez la même version sur les deux PC Windows. Vous devez disposer de .NET Framework 4.8. Le codec est inclus. Ne téléchargez pas de DLL séparée et ne transmettez vos paramètres personnels à personne.

L'application démarre par défaut en coréen. Ouvrez le menu en haut à droite, sélectionnez « Paramètres », puis choisissez votre langue. Les sept langues d'interface fonctionnent hors ligne.

☰ → 설정 → 언어
☰ → Paramètres → Langue

──────────────────────────────
Rejoindre une salle sans enregistrer de PC

Salons → Créer / Rejoindre

Ouvrez le troisième onglet. Saisissez un pseudonyme, un nom de salle et un mot de passe (de 8 à 128 caractères). Créez la salle sur l’un des PC. Sur l’autre PC, rejoignez-la en indiquant le même nom de salle et le même mot de passe.

Afficher l'écran / Contrôle à distance

Sélectionnez un participant. Demandez l’affichage de l’écran ou le contrôle à distance. Rejoindre une salle ne donne pas l’autorisation de contrôler un autre ordinateur.

Vérifiez les autorisations demandées. Lors de la première connexion, comparez les codes de sécurité sur les deux PC via un canal sécurisé distinct avant de donner votre accord.

L'accès en tant qu'invité nécessite un serveur compatible. Les identifiants d'invité sont temporaires et ne peuvent pas être utilisés pour gérer le serveur. Quitter la salle met fin aux sessions associées.

──────────────────────────────
Se connecter à l’aide d’un identifiant PC

Demandez à l’administrateur du serveur l’identifiant et le mot de passe du serveur. Saisissez-les dans les paramètres du serveur pour enregistrer chaque PC. Ces identifiants sont différents de l’identifiant et du mot de passe du PC.

Dans l’onglet « Accueil », saisissez l’identifiant de l’autre PC. Laissez le champ « Mot de passe du PC » vide pour demander une validation. Un mot de passe incorrect est rejeté.

L'accès automatique est activé par défaut pour les connexions via l'identifiant PC. Toute personne connaissant votre mot de passe PC temporaire ou fixe peut contrôler cet ordinateur sans demande de confirmation tant que l'application est en cours d'exécution. Désactivez l'accès automatique dans les paramètres d'accès au PC pour exiger une validation.

──────────────────────────────
Arrêter le partage d'écran

La modification d’un mot de passe ne met pas fin à une session active. Utilisez le bouton « Arrêter le partage » ou le menu de la barre d’état système sur le PC partageant. Vous pouvez également fermer la visionneuse.

──────────────────────────────
Quels sont les changements par rapport à la précédente version d’aperçu public ?

• L’application porte désormais un nouveau nom, arbore un logo doré et dispose d’une boîte de dialogue « À propos » indiquant la version exacte et le nom du développeur. Les versions antérieures conservent leurs noms d’origine.

• Les salles privées prennent désormais en charge les invités temporaires, les listes de participants, les demandes distinctes de visualisation et de contrôle, ainsi que l’autorisation facultative accordée à un pair vérifié pour la visite en cours uniquement.

• Les paramètres d’affichage regroupent désormais la qualité, la résolution, la fréquence d’images, les autorisations, les ordinateurs de confiance et les diagnostics. Les onglets, boutons et listes déroulantes s’adaptent au thème et à la taille du texte.

• Au démarrage d’une session, la fenêtre principale se minimise. L’indicateur de partage reste accessible depuis la barre des tâches et la zone de notification. En mode de visualisation normale, le pied de page n’affiche que la fréquence d’images.

• Sur les PC Windows 64 bits compatibles, les images animées peuvent utiliser le format H.264. Les images fixes peuvent être optimisées sans perte lorsqu’elles respectent la limite de taille. Le format JPEG est utilisé à titre de solution de secours.

• La fréquence d’images maximale est une limite, et non une garantie. La connexion directe permet des intervalles entre les images plus courts que la connexion par relais. Les performances réelles dépendent à la fois des ordinateurs et du réseau.

• Les coordonnées de la souris et les touches de modification gauche et droite sont gérées avec plus de précision. Tant que la visionneuse a le focus et que le contrôle est autorisé, elle peut transmettre la touche Windows et certains raccourcis système. Quittez la visionneuse pour utiliser les raccourcis locaux.

• Pour le texte coréen, utilisez la boîte de dialogue de saisie de texte distincte pour composer jusqu’à 16 caractères localement. Les frappes de touches ordinaires dépendent toujours de la méthode de saisie de l’ordinateur distant.

• Les diagnostics indiquent désormais la synchronisation et la qualité sans enregistrer le contenu de l’écran ni le texte saisi. Une réinitialisation de la connexion n’est pas considérée comme une fin normale tant que le serveur ne l’a pas confirmée.

──────────────────────────────
Opérateurs de serveur

Le package serveur Linux est réservé aux administrateurs. Il nécessite le runtime ASP.NET Core 10. Sauvegardez votre configuration, vos certificats et votre état avant de procéder à la mise à niveau. Le redémarrage du serveur ferme les sessions et efface les salles.

Le client n’installe pas de serveur et ne fournit pas d’accès garanti à un relais public. L’application Windows n’est pas un service système et ne peut pas contourner le bureau sécurisé.

Configuration du serveur
https://github.com/BC-0217/AADesk/blob/main/docs/SERVER_SETUP.md

Résultats des tests et limitations connues
https://github.com/BC-0217/AADesk/blob/main/docs/VERIFICATION.md

Notes techniques complètes
https://github.com/BC-0217/AADesk/blob/main/docs/RELEASE_NOTES_v0.1.0-preview.57.md

Ce guide a été traduit à l'aide de DeepL. L'application ne nécessite pas de clé API de traduction.
