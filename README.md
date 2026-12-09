# Signal Portable

Lanceur **portable** et **auto-mis à jour** pour [Signal Desktop](https://signal.org/) sous Windows.
Un seul exécutable de ~30 Ko : copiez-le sur une clé USB, lancez-le, et Signal s'exécute
avec **toutes ses données dans le dossier portable**. Aucune installation, aucun droit administrateur.

> Projet **non officiel**, sans lien avec Signal Messenger LLC.
> Signal est une marque de Signal Technology Foundation. Ce projet ne redistribue pas Signal :
> il télécharge la version officielle directement depuis `updates.signal.org`.

## Fonctionnalités

- **Zéro installation** : au premier lancement, Signal Desktop est téléchargé depuis les serveurs officiels et extrait dans `App\Signal`.
- **Mises à jour automatiques** : à chaque démarrage, la dernière version est vérifiée et installée si nécessaire.
- **Sécurité des mises à jour** :
  - empreinte **SHA-512** vérifiée par rapport au manifeste officiel de Signal ;
  - **signature Authenticode** vérifiée (le fichier doit être signé par *Signal Messenger*) ;
  - remplacement **atomique** : en cas d'échec, l'ancienne version reste utilisable.
- **100 % portable** : profil, messages, clés, cache et fichiers temporaires restent dans `Data\` ; les temporaires sont supprimés à la fermeture.
- **Bouton « Mettre à jour » de Signal compatible** : l'installeur officiel lancé par Signal installerait Signal sur le PC hôte. Le lanceur le bloque, fait la mise à jour en mode portable, puis relance Signal.
- Une seule instance par dossier ; un second lancement ramène la fenêtre de Signal au premier plan.
- x64 et ARM64 détectés automatiquement.
- Fonctionne hors ligne une fois Signal téléchargé.

## Installation

1. Téléchargez `SignalPortable.zip` depuis les [Releases](../../releases).
2. Extrayez-le où vous voulez (clé USB, disque externe, dossier synchronisé…).
3. Lancez `SignalPortable.exe`, puis liez Signal à votre téléphone avec le QR code.

```
SignalPortable\
├── SignalPortable.exe
├── SignalPortable.ini     options (créé au premier lancement)
├── App\Signal\            Signal Desktop (géré automatiquement)
└── Data\                  vos données Signal + SignalPortable.log
```

> `Data\` contient la clé de chiffrement de votre base de messages.
> Utilisez de préférence un support chiffré (BitLocker To Go, VeraCrypt…).

## Configuration (`SignalPortable.ini`)

| Clé          | Défaut | Description                                                      |
|--------------|--------|------------------------------------------------------------------|
| `AutoUpdate` | `true` | Vérifier et installer les mises à jour de Signal au démarrage.   |
| `Args`       | *(vide)* | Arguments supplémentaires pour Signal, ex. `--start-in-tray`.  |

Forcer une vérification de mise à jour : `SignalPortable.exe --portable-update`.

## Prérequis

Windows 10 (1803+) ou Windows 11 — utilise le `tar.exe` et le .NET Framework 4.x intégrés à Windows.

## Compiler

Aucun SDK nécessaire, le compilateur C# de Windows suffit :

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Zip
```

Résultat dans `dist\SignalPortable\` et `dist\SignalPortable.zip`.
Chaque tag `v*` poussé sur GitHub produit automatiquement une release (voir `.github/workflows/release.yml`).

## Fonctionnement

1. Lecture de `https://updates.signal.org/desktop/latest.yml` (version, fichier, SHA-512).
2. Téléchargement de l'installeur officiel, vérification SHA-512 et Authenticode.
3. Extraction de l'archive 7z de l'application contenue dans l'installeur avec `tar.exe`, **sans exécuter l'installeur**.
4. Lancement de `Signal.exe --user-data-dir=Data` avec `TEMP` redirigé vers le dossier portable.

## Licence

[MIT](LICENSE) pour le code de ce lanceur. Signal Desktop est distribué sous licence AGPL-3.0 par Signal Messenger LLC.
