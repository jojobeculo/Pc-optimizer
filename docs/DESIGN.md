# Système de design FrameCore

## Direction artistique (2.2)

**« Nordique chaleureux »** : épuré comme une page produit, chaleureux comme un intérieur scandinave. Fond lin
(#F6F3EE), cartes papier blanc à filet fin, barre latérale bouleau (#EFE9E0), texte encre (#1C1A17) ; le soir, un
anthracite chaud (#141210) et un texte crème — jamais de bleu froid. Une seule famille de caractères (Inter), de grands
titres gras, des libellés en minuscules. Les actions principales sont des **pilules encre** (blanc sur encre le jour,
encre sur crème le soir).

Les **couleurs vives** sont réservées aux détails : orange #FF6B2C, bleu #2F7BF6, violet #8B5CF6, vert #22C55E,
jaune #FFB400, rose #FF3D7F (+ sarcelle, indigo, rouge, ciel pour les tuiles). Elles colorent les tuiles d'icône de la
barre latérale et des en-têtes de page (comme des réglages système), les courbes, anneaux, barres, pastilles d'état et
badges ; le texte coloré utilise des teintes plus foncées pour rester lisible. Signature : dégradé orange → corail sur
les progressions.

Animations : les cartes apparaissent l'une après l'autre (fondu + légère montée), les pages glissent en fondu, les
anneaux et les chiffres s'animent jusqu'à leur valeur, les boutons se compriment au clic ; tout est coupé si Windows
désactive les animations.

## Évolutions 2.3

- **Actions principales** : dégradé chaud #CC4A0A → #D6336C (texte blanc, contraste ≥ 4,6:1) avec une lueur orange floue
  derrière ; au survol le bouton grossit de 3 % et le dégradé coule doucement, à la pression il se comprime. Plus aucun contour
  noir. (La forme et le traitement des choix sélectionnés ont changé en 2.3.1, voir plus bas.)
- **Une couleur par composant**, partout (`Infrastructure/Palette.cs`) : processeur #FF6B2C, carte graphique #2F7BF6,
  mémoire #8B5CF6, stockage #12A89A, système #F5A300, réseau #0EA5E9. Les valeurs restent écrites en couleur de texte (contraste).
- **Échelle de température** (`TempScale`) : bleu 30 °C → vert 50 → jaune 68 → orange 80 → rouge 90 → violet 98, avec des
  seuils de niveau propres au processeur et à la carte graphique ; courbes en dégradé vertical.
- **Lecture progressive** : l'essentiel d'abord (cartes), le détail derrière « En savoir plus » ou « Voir les N mesures ».
- **Graphiques au survol** : repère vertical, point et info-bulle (valeur, « il y a 12 s » en direct, « à 12 s » pour une mesure).
- **Réduire les animations** (Paramètres) coupe les animations de FrameCore en plus du réglage de Windows.

## Évolutions 2.3.1 — plus aucune pilule

- **Formes** : les contrôles sont des rectangles adoucis (8 px de rayon, 6 px pour les petits boutons, 5 px pour les
  étiquettes) ; les cartes gardent 16 px. Aucun élément allongé aux bouts ronds (boutons, segments, étiquettes, interrupteur).
- **Boutons** : l'action principale est un bloc en dégradé chaud avec un reflet sur sa moitié haute et une lueur colorée
  dessous (grossit et s'anime au survol) ; les petites actions répétées dans une liste (Appliquer, Corriger…) sont teintées au
  repos et ne se remplissent du dégradé qu'au survol ; les liens vers le web ont leur propre style (texte orange + flèche
  « quitte l'application »), alignés sur le texte.
- **Onglets de page** : mots posés sur un filet, l'onglet choisi est souligné d'une barre en dégradé qui pousse depuis la
  gauche avec une lueur douce ; la graisse ne change jamais, rien ne bouge.
- **Valeurs choisies** (segments, niveaux) : teinte chaude légère, bord en dégradé qui glisse, lueur dessous, +4 % de taille.
  Seuls les boutons sont remplis du dégradé : un choix ne ressemble plus à un bouton à cliquer.
- **Interrupteur** : piste rectangulaire, curseur carré blanc ; dégradé quand il est activé.
- **Barre du haut flottante** : la page défile dessous et y apparaît floutée (verre dépoli). Le flou est une image calculée
  une fois, à demi-résolution, et recalculée seulement quand la page bouge : coût nul au repos (un flou recalculé à chaque
  image coûtait un processeur entier). Les courbes processeur / carte graphique / mémoire n'ont plus de cadre : un trait
  lumineux de leur couleur et un dégradé dessous.
- **Lisibilité** : textes secondaires 12,5 px et légendes 11,5 px (+0,5 px) ; accords « 1 modification / 2 modifications »
  partout au lieu de « modification(s) ».

## Marque (2.3.1)

- **Le signe** : trois cadres arrondis entrelacés — orange processeur, bleu carte graphique, violet mémoire — tournés à 120°
  comme une turbine, autour d'un cœur lumineux. Chaque cadre passe au-dessus d'un autre et sous le troisième (tressage
  alterné) : le cadre qui passe dessous est simplement interrompu, ce qui marche sur n'importe quel fond.
- **Une seule géométrie** (`build/brand/make_brand.py`) produit tout : l'icône Windows (dessin renforcé jusqu'à 24 px), le
  PNG, le SVG, les images de l'installateur, la bannière du README et `BrandGeometry.g.cs`, que l'application dessine en
  vectoriel (`BrandMark`) : barre latérale, ouverture, carte « À propos », motif de l'accueil, rapport PDF.
- **Fond** : blanc chaud, nuages flous des couleurs des composants (orange, bleu, violet, sarcelle) ; jamais d'aplat sombre.
- **Ouverture** (`SplashOverlay`) : les trois cadres arrivent de trois directions en tournant et se tressent, le nom
  apparaît ; quand la fenêtre est prête, ils s'envolent en grossissant et les nuages s'ouvrent sur l'application
  (≈ 2 s, jamais bloquant, supprimée si les animations sont réduites).
- **Arrivée sur une page ou un onglet** : anneaux, barres, compteurs, courbes et barres de progression repartent de zéro
  et se remplissent les uns après les autres (40 ms d'écart).

## Évolutions 2.4 — lisible d'abord, détail sur demande

- **Une ligne, puis une flèche** : chaque constat, conseil, jeu ou réglage montre d'abord son titre et l'essentiel
  (« Jeu trouvé », « 3 mises à jour installables ») ; le reste est replié derrière un petit bouton « Détails » à flèche
  (`Toggle.More`). Les longs textes des Paramètres, de l'Optimisation et de l'Overclocking sont repliés de la même façon.
- **Parcours en étapes** : l'overclocking du processeur se lit en quatre pages (votre processeur → dans le BIOS → dans
  Windows → stabilité) avec « Étape suivante » ; le processeur est annoncé en premier, en grand.
- **Instruments** (`Infrastructure/Instruments.cs`) : fréquence en vu-mètre vertical (maximum en haut, l'aiguille oscille
  avec la mesure), température en thermomètre coloré par l'échelle `TempScale`, puissance en jauge qui change de couleur ;
  mêmes instruments pour le processeur, la carte graphique (charge, température, fréquence, puissance, VRAM) et la mémoire.
- **Courbes** : la courbe glisse en continu entre deux mesures (translation animée rendue par le fil de rendu, 30 images/s) ;
  au survol, la valeur de l'instant s'affiche dans une bulle au-dessus du point, sur tous les graphiques.
- **Barre latérale** : chaque icône reprend le dégradé de sa page (même teinte que l'en-tête de la page) ; Paramètres seul en
  gris ; le mode Pro est un bouton rectangulaire gris acier avec une texture rouge/orange et son nom en bordeaux cerné de noir.
- **Cases à cocher** : carré adouci de 19 px, rempli du dégradé de marque avec une coche blanche qui grandit à la sélection.
- **Couleurs d'état** : vert à jour, ambre à vérifier, rouge à faire en premier ; les listes d'amélioration et de pilotes sont
  classées dans cet ordre.
- **Marque** : le signe est plus aérien (rubans arrondis plus fins, sans fond), l'icône de la barre des tâches est
  transparente ; l'ouverture se joue quand la fenêtre est réellement affichée.

## Jetons (`src/FrameCore.UI/Themes`)

| Fichier | Contenu |
|---|---|
| `Colors.Dark.xaml` / `Colors.Light.xaml` | Couleurs sémantiques : `Bg0`, `Bg1`, `Card`, `CardHover`, `Inset`, `Border`, `BorderStrong`, `Text`, `TextMuted`, `TextFaint`, `Accent` (+ `Hover`, `Pressed`, `Soft`, `Text`), `OnAccent`, `Success`, `Warning`, `Danger`, `Info`, `Neutral` (+ variantes `Soft`), `Chart1..4`, `Grid`, `Focus` |
| `Tokens.xaml` | Polices, échelle typographique, espacements (grille de 4 px), rayons, durées d'animation |
| `Icons.xaml` | 68 icônes Lucide converties en géométries WPF (trait 2 px sur grille 24) |
| `Styles.xaml` | Composants : textes, cartes, badges, bannières, boutons, navigation, segments, interrupteurs, cases, champs, listes déroulantes, tableaux, barres de défilement, info-bulles, anneau de focus |
| `Templates.xaml` | Modèles métier : constats, fiches d'optimisation, valeurs actuelle/proposée, lignes de propriétés |

Contrastes mesurés (WCAG) — thème jour sur carte blanche : texte 17,4:1, secondaire 7,8:1, discret 5,8:1, vert 5,0:1,
ambre 5,0:1, rouge 5,0:1, bleu 5,2:1, orange (texte) 5,2:1 ; sur le fond lin : discret 5,3:1, couleurs ≥ 4,5:1 ; bouton
encre 17,4:1. Thème soir sur carte #201D1A : texte 14,9:1, secondaire 7,3:1, discret 5,1:1, couleurs ≥ 6:1. Tous les
textes atteignent le niveau AA (4,5:1).

## Typographie

| Rôle | Police | Taille / graisse |
|---|---|---|
| Titres de page, sections, grands chiffres | Inter | 30 / 19 px gras, chiffres 30–40 px gras tabulaires |
| Texte, interface | Inter | 13,5 px (corps), 14,5 px (sous-titres), 12,5 px (secondaire), 11,5 px (légendes) |
| Valeurs techniques (registre, versions, journal) | Inter, chiffres tabulaires (Consolas dans les reproductions d'écrans BIOS) | 11–12 px |

Une seule famille, embarquée (SIL OFL 1.1) pour un rendu identique hors ligne ; repli Segoe UI pour les glyphes absents.

## Composants

Boutons (principal, secondaire, discret, danger, petit, icône) avec survol, pression (léger rétrécissement), désactivé
(opacité 45 %) ; cartes (standard, héros, interactive) ; segments pour les choix exclusifs ; interrupteurs ; jauge
annulaire ; **progression par étapes** (un segment par étape réelle, rempli selon la fraction réelle, barre indéterminée
quand la durée est inconnue) ; badges de confiance et de statut ; tableaux de données sobres.

## Mouvement (`Infrastructure/Motion.cs`)

| Animation | Durée | Usage |
|---|---|---|
| Transition de page | 220–280 ms, glissement 14 px + fondu | changement de page |
| Entrée décalée | 260–320 ms, +45 ms par élément | cartes de niveau, tuiles |
| Comptage | 650 ms | FPS, compteurs, indice |
| Barres et jauge | 600–900 ms | barres FPS des jeux, jauge du tableau de bord, progression |
| Survol / pression | 80–180 ms | boutons, navigation |

Aucune animation permanente ; aucune action réelle n'attend une animation ; tout est désactivé quand Windows a les
« Effets d'animation » désactivés (`SPI_GETCLIENTAREAANIMATION`).

## Accessibilité

Anneau de focus visible (2 px) sur tous les contrôles interactifs, navigation au clavier, noms accessibles sur les
boutons-icônes, zones cliquables ≥ 30 px, mise à l'échelle Windows respectée (WPF vectoriel, `PerMonitorV2`), fenêtre
limitée à l'écran disponible, thèmes sombre et clair.

## Outils de conception étudiés

| Outil | Constat dans cette session |
|---|---|
| Penpot (serveur MCP officiel) | non disponible dans l'environnement : aucun serveur Penpot connecté |
| Figma (serveur MCP officiel) | nécessite une authentification non réalisée ; non utilisé |
| Xfield (Orvio) | non vérifiable (produit et licence non accessibles) ; non utilisé |

Le système de design est donc défini directement dans le code (jetons, styles, icônes SVG converties, contrôles dessinés),
ce qui garantit que l'application ne dépend d'aucun service externe. Les captures de chaque écran sont produites
automatiquement par la CI (`FrameCore.exe --ui-tour`) pour vérifier le rendu réel sous Windows.
