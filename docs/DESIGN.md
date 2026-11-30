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
| Texte, interface | Inter | 13,5 px (corps), 14,5 px (sous-titres), 12 px (secondaire), 11 px (légendes) |
| Valeurs techniques (registre, versions, journal) | Inter, chiffres tabulaires (Consolas dans les reproductions d'écrans BIOS) | 11–12 px |

Une seule famille, embarquée (SIL OFL 1.1) pour un rendu identique hors ligne ; repli Segoe UI pour les glyphes absents.

## Composants

Boutons (principal, secondaire, discret, danger, petit, icône) avec survol, pression (léger rétrécissement), désactivé
(opacité 42 %) ; cartes (standard, héros, interactive) ; segments pour les choix exclusifs ; interrupteurs ; jauge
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
