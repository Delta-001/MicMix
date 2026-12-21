# MicMix 1.4 — Windows

Votre microphone reste dans le mix. Le clic sur le petit overlay ou **F8** ajoute / retire le son PC. Les applications conservent toujours la même entrée microphone virtuelle.

## Installation rapide

1. Installer **[VB-CABLE](https://vb-audio.com/Cable/)** (en administrateur, puis redémarrer).
2. Télécharger **[MicMix.exe](https://github.com/Delta-001/MicMix/releases/latest/download/MicMix.exe)** depuis la [dernière release](https://github.com/Delta-001/MicMix/releases/latest) et le lancer. C’est un exécutable unique : aucun runtime .NET à installer.

Windows SmartScreen peut afficher un avertissement (exécutable non signé) : **Informations complémentaires → Exécuter quand même**. Détails ci-dessous dans [Première configuration](#première-configuration).

## Nouveautés 1.4

- **Bouton « Mettre à jour »** dans les paramètres : un clic cherche une nouvelle version, un second l’installe et redémarre MicMix. Aucune recherche n’est faite sans clic. Le fichier vient des releases GitHub du projet et son empreinte SHA-256 est vérifiée avant l’installation.
- **Icône Windows** redessinée pour les petites tailles, et assortie dans la zone de notification.

## Nouveautés 1.3

- **Nouvelle interface (1.3.1)** : paramètres regroupés par thème, overlay plus compact, menu de notification sombre et icône propre à MicMix.
- **Vidéos trop fortes (1.3.1)** : un son PC trop fort est ramené au niveau d’une voix et ne fait plus baisser le micro. Les sons faibles ne sont pas amplifiés. Le volume du casque ne change pas.
- **Son PC baissé quand vous parlez** : réglable dans les paramètres, activé par défaut (30 % du volume conservé). Seul le son envoyé dans le micro virtuel baisse, pas celui du casque. Le bruit de fond et les clics brefs sont ignorés.
- **Beaucoup moins de CPU** : la lecture des périphériques ne prend plus que quelques millisecondes, contre 2,5 s toutes les 30 s avec 23 périphériques.
- **Priorité audio Windows (MMCSS)** pour la capture et le rendu, afin qu’un jeu gourmand ne retarde plus le micro.
- **Paramètres protégés** : la version précédente est gardée dans `settings.json.bak` et restaurée si le fichier est endommagé.
- **Limiteur plus doux** : il anticipe les pics de 2 ms au lieu de réagir dessus.

## Nouveautés 1.2

- **Synchronisation d’horloge** : chaque micro et chaque application ont leur propre horloge, jamais exactement celle du câble virtuel. MicMix ajuste désormais en continu le rééchantillonnage (±0,5 % max, inaudible) pour garder un tampon constant. Ce tampon s’adapte au matériel (20 ms minimum, en pratique 20 à 40 ms) : il couvre la plus grande lecture du câble plus le plus gros paquet du micro, grandit après une coupure puis se réduit lentement. Fini les coupures de 60 ms toutes les quelques minutes et la latence qui varie au fil de la session. L’état est visible dans les paramètres (tampon, compensation en ppm, resynchronisations).
- **Sortie de veille** : correction d’une boucle infinie qui pouvait occuper un cœur CPU par application capturée après la veille. À la reprise, tous les flux audio sont recréés proprement.
- **Applications protégées** (anti-cheat, processus élevés) : capturées malgré le refus de lecture de leur heure de démarrage ; les échecs sont réessayés avec un délai croissant (5 s → 60 s) au lieu de saturer le journal.
- **Statut plus précis** : une application en échec n’affiche plus l’ensemble du son PC comme indisponible ; le nombre d’applications en échec est indiqué.

## Exclure Discord ou d’autres applications

Dans **Paramètres → Exclure certaines applications du son PC → Choisir les applications à exclure…**, cocher les applications dont le son ne doit pas être transmis. **Cochée = exclue du micro virtuel**, sans changer ce que l’on entend dans le casque. Discord, Discord Canary et Discord PTB sont exclus par défaut.

La liste montre les applications ayant une session audio et les exclusions mémorisées. Le champ de recherche et l’option « Afficher aussi les processus sans session audio » permettent de choisir une application déjà lancée avant qu’elle joue un son. Les noms `.exe` sont mémorisés ; les nouveaux PID sont reconnus après un redémarrage de l’application. Une application fermée reste dans les exclusions jusqu’à ce qu’on la décoche.

Le mode filtré utilise **la capture Windows par processus sur toutes les sorties audio**, indépendamment du casque choisi. Le sélecteur de sortie à capturer est donc désactivé dans ce mode. Pour revenir à la capture complète d’une seule sortie, décocher le filtrage ; les voix de Discord seront alors à nouveau capturées si elles jouent sur cette sortie.

Les exclusions concernent l’application entière et ses sous-processus : exclure le navigateur exclut tous ses onglets. Le mix de MicMix lui-même est toujours exclu pour éviter une boucle. Les sons système Windows sans processus audio identifiable ne sont pas inclus en mode filtré. La découverte des applications prend jusqu’à environ deux secondes. Lors d’un changement d’exclusions, seule la branche PC est brièvement suspendue ; le micro physique continue. Les quelques millisecondes déjà mises en tampon dans le câble restent inévitables.

Cette fonction nécessite **Windows 11 / build 20348 ou supérieur**. Si une capture est indisponible ou échoue, MicMix garde les exclusions et signale l’erreur ; il ne revient pas silencieusement à la capture globale. Windows capture des arbres de processus : si un parent autorisé contient un enfant exclu, le parent peut être omis aussi afin de respecter l’exclusion. Aucun pilote supplémentaire ni réglage Discord n’est nécessaire pour cette fonction.

## Première configuration

1. Installer **VB-CABLE** depuis [VB-Audio](https://vb-audio.com/Cable/). Extraire le ZIP, exécuter `VBCABLE_Setup_x64.exe` **en tant qu’administrateur**, cliquer sur **Install Driver**, puis redémarrer Windows comme recommandé par l’éditeur. L’application ne développe ni n’installe de pilote en silence.
2. Lancer `MicMix.exe` téléchargé depuis les [releases](https://github.com/Delta-001/MicMix/releases/latest) (autonome, aucun prérequis). Si vous compilez vous-même avec `build.ps1`, lancer plutôt `artifacts\MicMix\MicMix.exe` en conservant les autres fichiers du dossier : cette version légère nécessite **.NET Desktop Runtime 9 x64**.
3. Dans MicMix, choisir le microphone physique, puis **CABLE Input** comme destination. Le mode automatique privilégie CABLE Input. Le filtrage par application est activé par défaut ; la sélection d’une sortie physique est utilisée uniquement lorsque ce filtrage est désactivé.
4. Dans Discord, Roblox ou le jeu, sélectionner **CABLE Output** comme microphone, une fois. **CABLE Input est la sortie de MicMix ; CABLE Output est l’entrée des applications.**
5. Garder le casque comme sortie Windows. Laisser MicMix ouvert dans la zone de notification. Fermer la fenêtre de paramètres conserve le mixage.

**OFF : micro uniquement. ON : micro + son PC.** Le point orange indique un périphérique manquant ou un flux indisponible : ON exprime alors la commande demandée, pas une preuve que le son atteint une application.

Voicemeeter est reconnu comme destination alternative, mais doit être lancé et router l’entrée choisie vers un bus B (par exemple B1), dont on choisit le microphone virtuel dans Discord. Les périphériques Voicemeeter installés seuls ne remplacent pas un câble autonome. MicMix ne configure pas Voicemeeter à votre insu. Un autre câble peut être sélectionné manuellement dans les destinations.

## Utilisation

- **Clic gauche / F8** : basculer le son PC ; rampe anti-clic de 4 ms sur la branche PC uniquement.
- **Glisser l’overlay** : déplacer, y compris entre écrans. La position est sauvegardée en pixels écran et ramenée dans une zone visible si un écran disparaît. Les écrans à coordonnées négatives sont pris en charge.
- **Clic droit** : paramètres, toggle, masquer, quitter. L’icône de notification propose les mêmes commandes ; son double-clic ouvre les paramètres.
- **Volumes séparés** : 0–200 %, micro à 100 % et PC à 35 % initialement. Mettre le micro à 0 le coupe volontairement ; le switch PC, lui, ne le coupe jamais.
- **Raccourci configurable** : saisir `F8` ou `Ctrl+Shift+F8`, puis Entrée ou quitter le champ. Un conflit est signalé ; l’ancien raccourci reste actif. Le maintien de la touche ne répète pas les bascules.
- **Visibilité** : toujours visible, masqué, ou uniquement lorsque des processus choisis sont ouverts. Donner les noms sans `.exe`, séparés par des virgules. La détection prend environ deux secondes.
- **Démarrage Windows** : option dans les paramètres, enregistrée pour l’utilisateur courant, sans privilèges administrateur. Lancement en arrière-plan après la première configuration. Si le dossier est déplacé, désactiver / réactiver cette option depuis le nouvel emplacement.
- Les changements sont sauvegardés automatiquement ; les volumes et bascules sont regroupés sur 350 ms pour éviter des écritures incessantes.

## Écho, appels et jeux

Avec le filtrage actif et Discord exclu, les voix des interlocuteurs ne sont pas ajoutées au mix PC. **Sans filtrage**, la capture inclut tout ce qui joue sur la sortie sélectionnée : séparer les sorties des appels et du son à capturer évite alors leur retour. Un casque évite aussi le retour acoustique vers le micro physique.

La suppression de bruit / réduction d’écho / sensibilité automatique des applications peut supprimer musique et sons : ajuster ces options si les sons PC arrivent mal. MicMix ne change pas ces réglages ni le microphone des autres applications automatiquement.

L’overlay est une fenêtre Windows normale au premier plan, sans injection ni contournement d’anti-cheat. Le **plein écran exclusif** peut le cacher ; privilégier le mode fenêtré sans bordure. Certains jeux ou bureaux sécurisés peuvent intercepter les raccourcis. Aucun affichage sur l’écran UAC n’est recherché.

## Audio et robustesse

- C# / WPF / .NET 9, NAudio 2.2.1, WASAPI partagé. Aucun Electron, service permanent, serveur réseau ou enregistrement audio sur disque. Seul le bouton « Mettre à jour » se connecte à Internet (GitHub).
- Capture au format natif du périphérique, conversion float, mono vers stéréo / réduction surround (LFE exclu), rééchantillonnage WDL vers 48 kHz. Le mixeur est indépendant de l’UI.
- Tampon demandé à la capture : 20 ms ; sortie : 30 ms. **Ce sont des paramètres, pas une latence totale mesurée.** Le pilote, les tampons Windows et Discord ajoutent leur propre délai.
- Compensation de dérive d’horloge par branche : ratio de rééchantillonnage ajusté en continu (régulation sur ~5 s, ±0,5 % max) autour d’un tampon cible adaptatif (20 à 80 ms). Une interruption de la capture reconstruit ce tampon avant de reprendre, plutôt que de produire une suite de micro-coupures.
- La branche PC est consommée même en OFF pour éviter de rejouer des sons passés. Les anciens blocs sont abandonnés après un retard de consommation ; aucune file audio illimitée.
- Limiteur stéréo à crête maximale 0,98, anticipation de 2 ms (ajoutée à la latence), relâchement progressif. Il protège du dépassement numérique ; baisser les volumes reste préférable à une limitation permanente.
- Notifications audio Windows pour les déconnexions, formats et périphériques par défaut ; vérification de secours toutes les 30 s. Les flux défaillants sont relancés toutes les 1,8 s. L’inventaire est partagé et lu sans ouvrir les clients audio. Chaque branche se reconnecte indépendamment. La disparition de la source PC laisse le micro tourner.
- Un périphérique explicitement sélectionné puis débranché reste sélectionné : pas de substitution silencieuse par un autre micro. Une coupure du micro physique, du câble, une mise en veille ou la fermeture de MicMix interrompt nécessairement la voix ; le mixeur reprend quand les périphériques reviennent.
- La sortie ne peut pas être simultanément la source loopback. Les microphones virtuels connus sont exclus des microphones physiques proposés.

## Données et diagnostic

Paramètres : `%LOCALAPPDATA%\MicMix\settings.json`. Journal technique sans audio : `%LOCALAPPDATA%\MicMix\micmix.log`, rotation à 1 Mo. Supprimer les paramètres, application fermée, rétablit les valeurs par défaut. Un JSON corrompu est mis de côté (`settings.json.corrupt`) et la sauvegarde précédente (`settings.json.bak`) est restaurée.

Commandes :

```powershell
.\MicMix.exe --background
.\MicMix.exe --diagnose "C:\chemin\peripheriques.json"
.\MicMix.exe --quit
```

Une seconde ouverture de MicMix ramène ses paramètres. Pour désinstaller : décocher le démarrage Windows, quitter MicMix, supprimer son dossier ; VB-CABLE est un composant distinct.

## Compilation et tests

Depuis la racine, avec le SDK .NET 9 :

```powershell
.\build.ps1
# Utiliser les paquets déjà présents dans le cache local :
.\build.ps1 -Offline
# Tests WASAPI réels, dans une session utilisateur Windows normale :
.\build.ps1 -Offline -HardwareTests
```

Le script restaure les dépendances verrouillées, compile Release, lance les tests, puis publie dans `artifacts\MicMix`. Fermer l’application avant de recompiler. Le test matériel émet deux sons synthétiques faibles **vers une sortie virtuelle** et calcule le RMS de son loopback ; il ne sauvegarde aucun enregistrement.

Résultats détaillés : `artifacts\test-results.json` et `VALIDATION.md`. Les tests matériels de reconnexion remplacent temporairement les identifiants dans un moteur de test, puis rouvrent les vraies sources ; ils ne débranchent ni ne désactivent les périphériques Windows. Le test synthétique valide un chemin WASAPI, pas la réception dans Discord.

Le drapeau de développement `--qa-overlay` rend l’overlay listable par les outils d’automatisation en lui donnant temporairement une entrée dans la barre des tâches. Ses dimensions, handlers de clic/glisser, topmost et NOACTIVATE restent les mêmes. Ne pas l’utiliser pour le lancement quotidien.

## Références

- [NAudio 2.2.1](https://github.com/naudio/NAudio/tree/v2.2.1)
- [Capture WASAPI NAudio](https://github.com/naudio/NAudio/blob/v2.2.1/NAudio.Wasapi/WasapiCapture.cs)
- [Capture par application — exemple officiel Microsoft](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/)
- [VB-CABLE officiel et instructions d’installation](https://vb-audio.com/Cable/)

Le pilote VB-CABLE préparé séparément dans `artifacts\VB-CABLE` provient de l’archive officielle Pack45. Il n’est pas intégré au code ni au ZIP de l’application et reste soumis à la licence de son éditeur.
