# Canopée sur Zune HD

Prototype C#/XNA pour consulter les issues et pull requests de [`AxaFrance/design-system`](https://github.com/AxaFrance/design-system). L’interface Metro, le défilement tactile et les transitions s’exécutent dans **Dorado**. Le navigateur affiche l’écran de l’émulateur et lui transmet les gestes.

Les données publiques sont lues en direct par une passerelle locale, sans jeton GitHub, dans la limite de 20 résultats par type et par état. En cas d’échec, l’app garde les dernières données reçues. La passerelle et la vue interactive écoutent uniquement sur `127.0.0.1`. Ce prototype utilise le réseau de l’ordinateur : ce n’est pas un paquet installable sur un Zune HD physique.

- [Binaires de la démo Dorado](documents/binaires/) (assemblies .NET et licence Dorado)
- [Captures d’écran](documents/captures/) et [vidéo de la démo](documents/captures/Canopee-Zune-HD-Interactions.mp4)

## Lancer les binaires sur macOS

Prérequis : .NET 8, Python 3.9+ et Swift (outils de ligne de commande Xcode). Depuis la racine du dépôt, générez les polices localement :

```sh
mkdir -p run/Content
python3 font_json.py Dashboard.spritefont | swift make-font.swift run/Content/Dashboard.xnb
python3 font_json.py Title.spritefont HelveticaNeue-Light | swift make-font.swift run/Content/Title.xnb
```

Le titre utilise Helvetica Neue Light dans l’émulateur macOS en remplacement de Segoe UI Light. Les polices système et le runtime .NET ne sont pas inclus dans le dépôt.

Dans un premier terminal, lancez la passerelle :

```sh
python3 -B bridge.py
```

Dans un second terminal, lancez l’émulateur :

```sh
dotnet documents/binaires/CanopeeLive.dll run --interactive
```

Ouvrez <http://127.0.0.1:8766/> et cliquez sur **actualiser**. Faites glisser la liste pour défiler, cliquez sur une ligne pour ouvrir le détail, puis sur la flèche blanche pour revenir à la même position. Un clic sur l’onglet actif ramène en haut de la liste.

Pour une exécution sans fenêtre qui génère des captures, remplacez `--interactive` par `captures`. Si vous changez le port de la passerelle (`bridge.py --port`), indiquez ce même port après `--interactive` ou `captures`. En mode interactif, vous pouvez également préciser le port du navigateur juste après celui de la passerelle.

## Compiler depuis les sources

Utilisez le SDK .NET 8 et un checkout propre de [Project Dorado](https://github.com/project-dorado/dorado-emu) au commit `8b1fee63b15e7e22c302bf0db0335b36c0efd4c8`. Le correctif fourni ajuste le placement des glyphes mis à l’échelle. Depuis ce dépôt :

```sh
git -C /chemin/vers/dorado-emu apply "$PWD/dorado-sprite-font.patch"
dotnet build CanopeeLive.csproj -c Release -p:DoradoSourceDir=/chemin/vers/dorado-emu/src
dotnet bin/Release/net8.0/CanopeeLive.dll run --interactive
```

Après avoir généré les polices, vous pouvez vérifier le défilement et la récupération après une panne sur un flux simulé, sans requête GitHub :

```sh
python3 -B check_retry.py dotnet bin/Release/net8.0/CanopeeLive.dll run captures-test
```
