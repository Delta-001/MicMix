# Validation MicMix — 9 septembre 2026

## Mise à jour 1.4 : bouton « Mettre à jour » et icône — 21 décembre 2026

Compilation Release sans avertissement ; **28 / 28 tests passent**.

- Mise à jour complète essayée sur une copie isolée (autre dossier de paramètres, serveur local) par de vrais clics sur le bouton : empreinte fausse refusée sans effet, 1.3.9 → 1.4.0 → 1.4.1 en environ 4 s chacune, paramètres conservés, aucun fichier résiduel, message clair hors connexion.
- Lecture et téléchargement de la release 1.3.1 réelle sur GitHub, empreinte conforme.
- L’exécutable n’est pas signé : la vérification garantit que le fichier est bien celui publié sur le dépôt GitHub, pas l’identité de son auteur.

## Mise à jour 1.3.1 : vidéos trop fortes — 21 décembre 2026

Signalement après un essai sur Discord. Reproduit par simulation avec micro et PC à 200 % : vidéo forte environ 17 dB au-dessus de la voix, voix baissée de 3 dB par le limiteur commun. Correction : le son PC est ramené à −18 dBFS RMS et 0,6 en crête **avant** le mixage. Signaux synthétiques ; à confirmer par un nouvel essai sur Discord.

Interface refaite, inspirée du style Raycast de la bibliothèque DESIGN.md (surfaces presque noires, bordures fines, un seul bouton blanc), avec le vert de MicMix. Segoe UI Variable remplace Inter, absente de Windows. Ajouts absents de la référence : interrupteurs, curseurs, niveaux et états d’alerte. Fenêtres contrôlées par rendu hors écran (680 et 580 px de large, son PC ON/OFF, câble absent) ; le menu de notification et l’affichage à d’autres échelles restent à vérifier à l’écran.

## Mise à jour 1.3 : CPU, priorité audio, baisse du son PC — 21 décembre 2026

Compilation Release sans avertissement ; **25 / 25 tests passent**. Tests matériels avec sons non relancés.

- Inventaire de 23 périphériques : **2 470 ms → 6 ms**. Résultat identique à NAudio (identifiants, noms, ordre), vérifié par un test.
- Moteur réel, 65 s, sortie Voicemeeter inutilisée, micro non ouvert, PC OFF, captures applicatives actives : **10,6 % → 2,4 %** d’un cœur. Threads de rendu et de capture applicative passés de la priorité 9 à 24 et 21.
- Baisse du son PC, limiteur et restauration des paramètres : signaux et fichiers synthétiques uniquement.
- Journal 1.2 du 19 octobre au 21 décembre : 8 393 resynchronisations du micro. Le lien avec la priorité des threads est une hypothèse.
- À confirmer en usage réel : baisse du nombre de resynchronisations en jeu ; seuil de détection de la voix avec le micro réel.

## Mise à jour 1.2 : synchronisation d’horloge et sortie de veille — 19 octobre 2026

Compilation Release (SDK .NET 9.0.315) sans erreur ni avertissement ; **20 / 20 tests passent** (`artifacts/test-results.json`). Tests matériels non relancés pour cette version : ils émettent des sons sur les câbles virtuels.

- Diagnostic veille (journal du 15/10) : `ArgumentNullException` dans la capture par application à la reprise, signature de `AUDCLNT_S_BUFFER_EMPTY` (paquet annoncé, tampon vide). Avec un flux silencieux, la même condition bouclait sans attente : 100 % d’un cœur par application capturée. Lecture désormais bornée et sortie de boucle sur tampon vide ; réinitialisation complète des flux sur `PowerModes.Resume`.
- Journal : 5 029 « Accès refusé » pour un seul PID (heure de démarrage protégée), une ligne toutes les ~2 s. Délai vérifié avant la requête, repli PID + nom, délai croissant 5 → 60 s.
- Nouveaux tests : producteur décalé de **+300, −300 et +2 000 ppm** pendant 10 minutes simulées ; aucune coupure après stabilisation, aucune surcharge, latence finale à moins de 12 ms de la cible de 20 ms, compensation mesurée proche de la dérive réelle. L’ancienne chaîne à ratio fixe perdait 60 ms toutes les ~3 minutes à +300 ppm.
- Premier essai réel avec une cible fixe de 20 ms : 11 coupures par minute sur CORSAIR HS80 sans fil, alors que la dérive était correctement compensée (les lectures du rendu dépassent parfois 20 ms). Cible rendue adaptative (lecture max + paquet max, +5 ms après une coupure, relâchement lent) et test de gigue ajouté (lectures 10/30 ms, paquets de 20 ms, 10 min simulées : aucune coupure après stabilisation).
- Essai réel après correction : **0 coupure** en 2 min 30, tampon 32 ms pour une cible de 31 ms, compensation d’environ +50 ppm.
- À confirmer en usage réel : absence de pic CPU après plusieurs mises en veille ; ligne « Micro synchronisé » dans les paramètres ; journal sans « resynchronisation » pendant une longue session vocale.

## Mise à jour 1.1 : exclusions d’applications

Le filtre Windows par processus est implémenté avec `ActivateAudioInterfaceAsync` et `VAD\\Process_Loopback`, sans injection ni réglage du volume des applications. Les exclusions sont normalisées par nom `.exe`, isolées dans les snapshots de paramètres et conservées après changement de PID. Le micro physique utilise toujours sa branche indépendante. Le mixeur ne capture pas deux fois un même arbre de processus et protège la sortie de MicMix contre sa propre recapture.

**20 / 20 tests passent**, compilation Release sans avertissement. Rapport : `artifacts/test-results-v1.1-hardware.json`. Les nouveaux tests utilisent deux vrais exécutables de test distincts, qui produisent des sinusoïdes à 1 000 et 3 000 Hz sur une sortie Voicemeeter séparée de CABLE Output/Discord. L’analyse est faite en mémoire : aucun son de conversation n’est enregistré.

- Application A exclue : amplitude A **0,00000**, application B conservée **0,04000**.
- Exclusion A retirée pendant le flux : amplitudes A et B **0,04000**.
- A et B exclues ensemble : silence vérifié.
- Processus A arrêté et relancé avec un nouveau PID : exclusion par nom conservée, B toujours audible dans la capture.
- Tests de noms contenant des points, exclusions multiples, arbres parents/enfants, snapshots immuables et persistance JSON.

Contrôle de l’interface Release : fenêtre « Applications exclues » ouverte, Discord détecté et coché ; iCUE coché manuellement puis décoché, avec vérification des deux sauvegardes JSON. Les exclusions finales sont Discord et ses variantes Canary/PTB. MicMix est relancé au même emplacement, micro Corsair actif et trois flux d’applications autorisées initialisés. PC Audio est resté OFF pendant cette vérification.

Échantillon de performance 1.1 avec micro et trois captures applicatives ouverts, PC OFF, deux fenêtres de paramètres visibles : **78,125 ms CPU sur 5,03 s**, **171,82 Mio résidents**, **114,72 Mio privés**. Ce sont des mesures sur cette machine, pas une garantie de charge ni une mesure de latence. Valeurs brutes : `artifacts/performance-v1.1.json`.

VB-CABLE est désormais présent sur la machine (CABLE Input / CABLE Output détectés). Les observations ci-dessous décrivent la livraison initiale 1.0 et son état antérieur à l’installation du câble. Le test d’exclusion confirme le filtrage local ; l’absence d’écho entendue par les interlocuteurs reste à confirmer dans le vocal réel.

## Historique : livraison initiale 1.0

## Livraison

Release compilée avec le SDK .NET 9.0.315 sur Windows 11 x64. Le script `build.ps1 -Offline` a restauré les dépendances verrouillées depuis le cache, compilé la solution sans erreur ni avertissement, exécuté les tests et produit `artifacts\MicMix\MicMix.exe`.

## Tests automatisés

- **14 / 14** tests du mixeur, formats, concurrence, persistance, résolution des périphériques et enregistrement des raccourcis : `artifacts\test-results.json`.
- **17 / 17** avec les tests matériels supplémentaires dans la session utilisateur Windows normale : `artifacts\test-results-hardware.json`.
- 2 000 bascules ON/OFF en plein rendu vérifient que la composante micro reste présente.
- Rééchantillonnage 44,1 / 48 / 96 kHz, conversion mono/stéréo, fréquence et RMS vérifiés.
- Saturation, NaN/infini, silence, bornage du retard audio et absence de rejeu des sons consommés en OFF vérifiés.
- Perte/reconnexion simulées par identifiants indisponibles : micro, source PC et sortie. Les flux WASAPI réels sont arrêtés et réouverts. La suppression temporaire de la branche PC laisse la capture micro active.
- 40 bascules pendant la capture réelle du micro **CORSAIR HS80** et du loopback casque.
- Sortie de test : **Voicemeeter Input**, déjà installé. Le test synthétique WASAPI envoie une sinusoïde de référence « micro » et une seconde « PC » sur cet endpoint, puis mesure son loopback. Aucun fichier de voix ou de son n’est enregistré.
- Résultats RMS mesurés : **OFF 0,02117 → ON 0,03489 → OFF 0,02117**. Ce résultat valide le rendu/mixage WASAPI sur l’endpoint testé ; il ne valide pas le bus d’un Voicemeeter fermé, ni Discord, ni un VB-CABLE encore absent.

Les essais de capture effectués initialement dans le bac à sable ont reçu `E_INVALIDARG` sur le micro physique. Les mêmes tests exécutés dans la session utilisateur normale passent. MicMix se lance sans droits administrateur ; seul le pilote externe nécessite une installation administrateur.

## Interface Windows observée

- Paramètres sombres et boutons lisibles après correction du fond, du menu contextuel et des rafraîchissements inutiles.
- Overlay **126 × 62** pixels à l’échelle testée, états ON vert et OFF sombre distinguables ; point orange quand le câble est absent.
- Clic gauche ON → OFF confirmé dans l’accessibilité et la capture de fenêtre.
- F8 confirmé dans MicMix, puis depuis **l’Explorateur Windows** : l’état et le JSON passent à ON.
- Glisser confirmé : position **(2400, 100) → (2332, 111)** ; le déplacement ne déclenche pas le switch.
- La position **(2332, 111)** et l’état sont restaurés lors d’un redémarrage de l’exécutable publié.
- Sélection du micro **CORSAIR HS80** dans la liste et persistance de son identifiant vérifiées.
- Le menu contextuel expose toggle, paramètres, masquer et quitter.
- La commande `--quit` ferme effectivement le processus ; les constructions suivantes réussissent après sa sortie.

Pour être repérable par l’outil Windows, l’overlay a été contrôlé avec `--qa-overlay` : seule sa présence dans la barre des tâches / son attribut de fenêtre outil changent. Les handlers, dimensions, topmost, NOACTIVATE et coordonnées sont ceux de la livraison. Le lancement quotidien n’utilise pas ce drapeau. Les actions de l’outil activent elles-mêmes leur fenêtre cible : elles ne constituent donc pas une preuve expérimentale du non-vol de focus pour un clic utilisateur. Le comportement est implémenté avec WS_EX_NOACTIVATE, MA_NOACTIVATE et les déplacements sans activation.

## Performance

Le profilage a identifié l’activation répétée des périphériques audio par l’inventaire. La version livrée utilise leurs propriétés, partage l’inventaire avec l’UI et attend les notifications de Windows ; une lecture de secours a lieu toutes les 30 secondes. L’overlay ne se redessine que lorsque son état change.

Échantillon local de **5,03 secondes**, paramètres et overlay visibles, **sans câble / sans mixage actif** : **0 ms CPU comptabilisée par Windows**, mémoire résidente **145,23 Mio**, mémoire privée **85,86 Mio**. Un court échantillon à zéro n’est pas une garantie de consommation nulle ; il ne couvre pas nécessairement le sondage de secours à 30 s. Valeurs brutes dans `artifacts\idle-performance.json`. La mémoire inclut WPF et .NET. La charge audio prolongée et la latence complète jusqu’à Discord ne sont pas mesurées.

## Étape Windows restante

**VB-CABLE n’est pas installé.** Voicemeeter possède des endpoints sur cette machine, mais son moteur n’est pas lancé ; MicMix ne le prend pas pour un câble autonome.

Paquet téléchargé depuis `https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack45.zip`, lien de la page officielle VB-Audio.

- SHA-256 ZIP : `B950E39F01AF1D04EA623C8F6D8EB9B6EA5C477C637295FABF20631C85116BFB`.
- Signature Authenticode de `VBCABLE_Setup_x64.exe` : **Valid**, signataire **BUREL VINCENT Entrepreneur individuel**.
- Installateur extrait : `artifacts\VB-CABLE\VBCABLE_Setup_x64.exe`.
- Aucun pilote installé, aucune UAC validée, aucun redémarrage imposé.

L’utilisateur doit lancer l’installateur en tant qu’administrateur, choisir Install Driver et redémarrer Windows selon l’éditeur. Ensuite, vérifier **CABLE Input** dans MicMix et **CABLE Output** comme microphone fixe dans Discord / les jeux.

## À confirmer après installation

Réception effective voix + son PC dans Discord/Roblox ; débranchement/rebranchement USB physique ; changement réel du format Windows pendant un flux ; veille/reprise ; écrans de DPI différents ; plein écran exclusif. L’option de démarrage Windows est implémentée mais n’a pas été activée sur la machine pendant les essais. Les limites d’overlay et de capture des interlocuteurs sont détaillées dans README.md.
