# csagent-tui

🌐 [English](README.md) · **Français**

Interface terminal plein écran pour [CSAgent](https://github.com/artydev/CSAgent), dessinée avec
[Termina](https://github.com/Aaronontheweb/termina). C'est un programme séparé qui pilote `csagent --api` :
CSAgent lui-même n'a aucune dépendance ni modification.

![csagent-tui : un agent vient de modifier un fichier](docs/screenshot.png)

## Fonctionnalités

- **Plusieurs agents en même temps**, chacun dans son [onglet](#onglets) avec sa session
- **[Sessions](#sessions)** : les lister, chercher, ouvrir, créer et supprimer sans quitter le programme
- **[Diff avant autorisation](#modifications-de-fichiers)** : voir ce qu'un outil va changer dans un fichier, puis l'autoriser ou le refuser
- **[Images](#images)** : envoyer une capture d'écran du presse-papiers au modèle de vision
- **[Serveurs MCP](#serveurs-mcp)** : les mêmes pour tous les onglets, ou différents pour chaque session
- **[Messages à l'avance](#messages-à-lavance)** : écrire les suivants pendant que l'agent travaille
- **[Alertes](#alertes)** : un son quand un agent a fini ou a besoin de vous pendant que vous êtes ailleurs
- **Historique des messages**, gardé d'un lancement à l'autre, avec recherche
- **Souris** : défiler, sélectionner et copier, coller, changer d'onglet
- **Cinq [thèmes](#thèmes)**, Dracula par défaut
- **Un seul exécutable natif** : pas de .NET à installer pour l'utiliser

## Téléchargement

Pour Windows x64, prenez le zip `win-x64` de la
[dernière version](https://github.com/artydev/csagent-tui/releases/latest) et extrayez-le dans le dossier de votre choix.
Il n'y a rien à installer. Le programme n'est pas signé : Windows peut afficher un avertissement la première fois.

Pour un autre système, ou pour modifier le code, voir [Compilation](#compilation).

## Démarrage

Il vous faut [CSAgent](https://github.com/artydev/CSAgent) et une clé pour son modèle. Mettez `CsAgent.exe` à côté de
`csagent-tui.exe`, ou donnez son chemin comme ci-dessous, puis lancez depuis le dossier de votre projet :

```powershell
$env:ALBERT_API_KEY = "votre-cle"
$env:CSAGENT_EXE = "C:\chemin\vers\CsAgent.exe"   # inutile s'il est à côté de csagent-tui ou dans le PATH
csagent-tui --session mon_projet
```

`csagent-tui` démarre CSAgent dans le dossier courant (port libre, clé créée pour l'occasion) et l'arrête en
quittant. Les options de CSAgent sont transmises (`--session`, `--model`, `--endpoint`, `--mcp-config`, `--yes`...).
Pour un serveur déjà lancé : `csagent-tui --url http://localhost:5050`, avec sa clé dans `CSAGENT_API_KEY`.

`--dry-run` est refusé : CSAgent 0.9.23 l'ignore en mode `--api`.

La barre du haut affiche le dossier de travail, et la ligne du bas la session et le modèle qui répond.

## Touches

| Touche | Action |
|---|---|
| `Entrée` | Envoyer, ou mettre le message en attente pendant que l'agent travaille |
| `Maj+Entrée` | Nouvelle ligne (`Ctrl+J` si le terminal ne distingue pas `Maj+Entrée`) |
| `↑` / `↓` | Messages précédents ; tapez d'abord quelques lettres pour chercher |
| Molette, `Page préc.` / `Page suiv.` | Défiler |
| `Ctrl+S` | Sessions : ouvrir, chercher, créer, supprimer |
| `Ctrl+T` / `Ctrl+W` | Nouvel onglet / fermer l'onglet |
| `F1` à `F9` | Changer d'onglet |
| `Ctrl+O` | Voir en entier la sortie du dernier outil (`Échap` pour fermer) |
| `Ctrl+Y` / `Ctrl+N` ou `Échap` | Autoriser / refuser un outil |
| `Ctrl+P` | Joindre l'image du presse-papiers (le clic droit le fait aussi, quand il n'y a pas de texte) |
| `Ctrl+K` | Copier en entier la dernière réponse |
| `Ctrl+L` | Effacer l'écran (l'agent garde la conversation en mémoire) |
| `Échap` | Arrêter la demande en cours, ou effacer le message et son image |
| `exit`, ou `Ctrl+C` deux fois | Quitter |

### Messages à l'avance

Pendant que l'agent travaille, `Entrée` met le message en attente : il part tout seul à la fin du tour, et plusieurs
partent l'un après l'autre. La zone de saisie affiche le prochain. Si vous arrêtez l'agent avec `Échap`, ou s'il finit sur
une erreur, les messages en attente ne sont pas envoyés : ils reviennent dans la zone de saisie.

### Alertes

Quand un agent a fini ou attend une autorisation et que vous semblez être ailleurs, le terminal émet son signal sonore et,
sous Windows, son bouton clignote dans la barre des tâches. `CSAGENT_TUI_ALERT=off` désactive cela.

Le titre de l'onglet du terminal indique aussi l'état : `● web` pendant que l'agent travaille, `! web` quand il attend une
autorisation, `✓ web` quand il a fini. Avec plusieurs agents, c'est l'état le plus pressant qui s'affiche. Le titre
d'avant revient quand vous quittez.

### Historique

Les 500 derniers messages sont gardés d'un lancement à l'autre, en clair, dans `%APPDATA%\csagent-tui\history.jsonl`
(`~/.config/csagent-tui` sous Linux). Un message qui commence par une espace n'est pas gardé ;
`CSAGENT_TUI_HISTORY=off` désactive le fichier.

### Souris

Faites glisser pour sélectionner, le texte est copié au relâchement (sans les cadres ni la barre de
défilement) ; un double-clic prend un mot, un clic droit colle le texte ou l'image du presse-papiers, et un clic sur un onglet l'affiche. La sélection porte sur ce qui est
visible à l'écran. Si un terminal ne s'y prête pas, `CSAGENT_TUI_MOUSE=off` lui rend la souris : il sélectionne lui-même, les
flèches font défiler et l'historique passe sur `Ctrl+↑` / `Ctrl+↓`.

## Images

![Une image jointe à un message](docs/image.png)

Copiez une image (`Win+Maj+S`, un navigateur...), appuyez sur `Ctrl+P`, puis écrivez votre question. L'image accompagne
ce message seulement, et `Échap` la retire ; sa taille reste affichée sur la zone de saisie jusque-là. CSAgent utilise alors son modèle de vision pour ce message
(`gemma-4-31b-it`, ou celui de `--vision-model`), puis revient au modèle habituel. 10 Mo au plus. Sous Linux, il faut
`xclip` ou `wl-clipboard`.

## Sessions

Une session est un dossier du dossier courant (`agent_memory` par défaut), comme dans CSAgent. `Ctrl+S` en affiche la liste,
la plus récente d'abord : `↑` `↓` puis `Entrée` pour ouvrir, quelques lettres pour chercher ou pour nommer une nouvelle
session, `Ctrl+D` pour supprimer (après confirmation ; seuls les fichiers de la session sont effacés). À l'ouverture, les
derniers messages sont réaffichés. Avec `--url`, les sessions
sont celles du serveur et ne se changent pas d'ici.

Pour ouvrir directement une session, ces trois commandes font la même chose :

```powershell
csagent-tui --session mon_projet
csagent-tui --mem mon_projet
csagent-tui mon_projet
```

Une session contient toute la conversation, en clair. Si le dossier courant est un dépôt Git, ajoutez ses sessions à
`.gitignore` pour ne pas les publier.

## Onglets

`Ctrl+T` ouvre un onglet avec un autre agent, sur la session de votre choix ; chacun a son CSAgent, sa conversation et son
message en cours, et tous travaillent en même temps. `F1` à `F9` (ou `Ctrl+Page préc.` / `Ctrl+Page suiv.`) changent d'onglet et
`Ctrl+W` ferme l'onglet courant. Dans la barre : une animation quand l'agent travaille, `!` quand il attend une autorisation,
`✓` quand il a fini sans que vous l'ayez vu. `Ctrl+Y` ne répond qu'à l'onglet affiché.

Les agents travaillent dans le même dossier. Si un fichier change pendant qu'une autorisation attend, la modification est
recalculée et redemandée. Évitez quand même de leur confier les mêmes fichiers.

## Serveurs MCP

Les options MCP de CSAgent fonctionnent ici aussi, et valent pour tous les onglets :

```powershell
csagent-tui --mcp http://localhost:8000/mcp
csagent-tui --mcp-stdio "npx -y @modelcontextprotocol/server-filesystem ."
csagent-tui --mcp-config mcp.json
```

`--mcp-for session=fichier` donne à une session son propre fichier, pour que les agents de deux onglets aient des
serveurs différents :

```powershell
csagent-tui --session web --mcp-for web=web.json --mcp-for donnees=donnees.json
```

Ici, le premier onglet a les serveurs de `web.json` ; `Ctrl+T` puis `donnees` en ouvre un deuxième avec ceux de
`donnees.json`. Pour cette session, le fichier remplace celui de `--mcp-config`, tandis que `--mcp` et `--mcp-stdio`
valent toujours partout. Les fichiers ont le format de `--mcp-config` :

```json
{ "mcpServers": { "fichiers": { "command": "npx", "args": ["-y", "@modelcontextprotocol/server-filesystem", "."] } } }
```

Chaque appel MCP demande une autorisation, sauf avec `--yes`. Chaque onglet démarre sa propre copie des serveurs stdio.
Avec `--url`, donnez ces options au serveur.

## Modifications de fichiers

![Une modification qui attend une autorisation](docs/approval.png)

Avant `write_file`, `edit_file`, `delete_file` ou `move_file`, la modification s'affiche sous forme de diff, calculé
comme le fera CSAgent. Les flèches, `Page préc.` / `Page suiv.`, `Début` et `Fin` le parcourent. Les caractères
invisibles sont écrits en clair, et un chemin hors du dossier de travail est signalé. Avec `--url`, l'appel brut
est affiché à la place : les fichiers du serveur ne sont pas forcément ceux de ce dossier.

## Thèmes

`CSAGENT_TUI_THEME` choisit le thème :
`dracula` (par défaut), `obsidian-code` (comme le thème de Notepad++ et Visual Studio), `obsidian` (comme
l'application de notes), `vivid` ou `calm`. Les trois premiers ont leur propre fond ; les deux autres gardent celui du terminal.
Les couleurs et les noms affichés des outils sont réunis dans `Style/Theme.cs`.

## Variables d'environnement

| Variable | Effet |
|---|---|
| `CSAGENT_EXE` | Chemin de CSAgent, s'il n'est ni à côté de `csagent-tui` ni dans le PATH |
| `CSAGENT_API_KEY` | Clé du serveur indiqué avec `--url` |
| `CSAGENT_TUI_THEME` | `dracula`, `obsidian-code`, `obsidian`, `vivid` ou `calm` |
| `CSAGENT_TUI_MOUSE=off` | Laisse la souris au terminal |
| `CSAGENT_TUI_ALERT=off` | Ni son ni clignotement quand un agent a fini ou attend une réponse |
| `CSAGENT_TUI_HISTORY=off` | Ne garde pas les messages d'un lancement à l'autre |

## Compilation

Avec le SDK .NET 10 et, pour l'exécutable natif, les outils de compilation C++ de Visual Studio :

```powershell
dotnet publish -c Release -r win-x64 -o publish
```

- `Program.cs` : options de la ligne de commande et démarrage
- `Agent/` : lancement de `csagent --api`, échanges avec lui, calcul des modifications de fichiers
- `Sessions/` : sessions de CSAgent et historique des messages saisis
- `Views/` : ce qui s'affiche (page, onglets, barre de titre, listes, diffs)
- `Input/` : souris, sélection, presse-papiers, Maj+Entrée, alertes
- `Style/` : thèmes et mise en forme du Markdown

## Licence

MIT, voir [LICENSE](LICENSE).
