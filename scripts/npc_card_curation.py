"""Editorial selections. IDs are equip_pack_cloths IDs, not item IDs.

Notes describe the evidence, not canonical ethnic or political ownership.
Enemy entries are selected by name and faction evidence, not aggression alone.
"""
PROFILES = {
    'Aegis Island': {
        'reading': 'An Aurorian military outpost, not a clear local civilian wardrobe. The Crimson Watch dominates the named group evidence; traders use imports from several regional sets.',
        'local': [1077], 'shared': [1184, 230], 'enemies': [],
        'caution': 'Tower-defense variants can reuse Watch clothing. Do not infer an island-native costume from the event NPCs.'},
    'Airain Rock': {
        'reading': 'The named Airain Rock dwarf sets make the strongest local signature: residents, scholars and knights each have distinct packs. Related resident and sage packs also turn up in Aubre Cradle.',
        'local': [1910, 1971, 1949, 1944], 'shared': [1175], 'enemies': [398],
        'caution': 'The Astra pack is also used elsewhere and by different NPCs. Here the Hidden Wing names indicate a hostile subgroup, not every wearer.'},
    'Arcum Iris': {
        'reading': 'Region E civilian, worker and garrison sets recur here and across Haranya. This is a regional wardrobe family rather than an Arcum-only uniform.',
        'local': [530, 429, 513, 418], 'shared': [1175], 'enemies': [170, 171, 181],
        'caution': 'Windbelt and Shadowhawk appearances are group clues; one NPC can travel or appear in an event.'},
    'Cinderstone Moor': {
        'reading': 'Region F workers and garrison clothing are the clearest civilian baseline. Bloodhand packs are a group signature shared with nearby western zones, not normal local dress.',
        'local': [1203, 1041, 1242, 1195], 'shared': [1175], 'enemies': [15, 22, 18, 19],
        'caution': 'Some guard-like and commoner packs are also assigned to hostile or possessed NPCs.'},
    'Dewstone Plains': {
        'reading': 'Region F military and militia clothing has a strong local presence, with some Region D explorers. Blackbeard packs are distinctive to this zone in the indexed world placements.',
        'local': [1041, 1170, 1200, 975], 'shared': [1175], 'enemies': [98, 100, 15],
        'caution': 'Blackbeard is a gang signature, not a civilian culture. A hostile NPC may reuse a garrison pack.'},
    'Falcorth Plains': {
        'reading': 'Region C soldiers, villagers and dervishes form a consistent civilian and military family, also found across nearby plains. Schima variants are a separate enemy group.',
        'local': [793, 866, 832, 791], 'shared': [1175], 'enemies': [922, 918, 925, 926],
        'caution': 'Regional packs also appear on reanimated residents. Treat the NPC identity, not the outfit alone, as evidence of hostility.'},
    'Gweonid Forest': {
        'reading': 'Region D arcanists, seers, hunters and recruits form a coherent forest-zone cluster. Some of those packs carry into other zones; the seer pack is concentrated here in this index.',
        'local': [971, 93, 974, 959], 'shared': [1175], 'enemies': [213, 120, 122, 269],
        'caution': 'Dahuta cultists share a group wardrobe across zones. They are not representative of ordinary forest residents.'},
    'Mahadevi': {
        'reading': 'Region E villagers, townspeople and laborers form the main civilian baseline, shared with other eastern zones. Salphira and Shadowhawk outfits are group-specific rather than village dress.',
        'local': [519, 513, 509, 452], 'shared': [1175], 'enemies': [898, 398, 1149],
        'caution': 'The same Shadowhawk and Astra packs can be used by friendly or hostile story characters. Review the named NPC, not just the pack.'},
    'Marianople': {
        'reading': 'Region A urban middle-class, servant and commander packs sit alongside a distinct student outfit and house clothing. These are city roles, not a single universal zone costume.',
        'local': [197, 427, 457, 313], 'shared': [1175], 'enemies': [201, 203, 403],
        'caution': 'School-uniform promotional packs also appear here. Do not count them as ordinary Marianople student dress.'},
    'Solzreed Peninsula': {
        'reading': 'Region F village, garrison and explorer packs create a strong western civilian baseline shared with nearby zones. Four Fingers and Bloodhands are separate gang wardrobes.',
        'local': [1241, 1239, 1199, 1218], 'shared': [1175], 'enemies': [23, 25, 29, 15, 22],
        'caution': 'Bloodhands appear in several western zones; their presence here does not make the group local to only Solzreed.'},
    'White Arden': {
        'reading': 'Region F civilian dress is present, but the named White Arden guardian packs provide a more specific local uniform than the common village wardrobe.',
        'local': [222, 217, 218, 1240], 'shared': [1175], 'enemies': [245, 244, 719],
        'caution': 'Guardian and renegade characters may reuse similar regional pieces. Use the named NPC and context when identifying enemies.'},
    'Windscour Savannah': {
        'reading': 'Region C villagers, soldiers and dervishes connect the savannah to the wider plains wardrobe. The Bonehoarders have their own identifiable pack family.',
        'local': [868, 793, 866, 832], 'shared': [1175], 'enemies': [869, 873, 1338],
        'caution': 'Bonehoarder and Silent Jade packs represent groups, not a default civilian style.'},
    'Halcyona': {
        'reading': 'Region P soldiers and craftspeople form a shared regional baseline. Wyrdwind clothing adds a house-specific layer rather than another civilian uniform.',
        'local': [713, 712, 721, 763, 192], 'shared': [1175], 'enemies': [409, 255],
        'caution': 'Brainwashed residents and soldiers reuse everyday clothing. The hostile wearer is not evidence that the underlying outfit belongs to a gang.'},
    'Hasla': {
        'reading': 'Region I noble and village packs stand beside Region B urban and military clothing. This is a mixed wardrobe, with Kosan Heirs as a separately named group.',
        'local': [1451, 1437, 582, 617], 'shared': [1175], 'enemies': [1446, 1445, 1394],
        'caution': 'Cursed villagers and royal guards can appear as enemies while wearing otherwise ordinary regional pieces.'},
    'Hellswamp': {
        'reading': 'The placed residents use Region P clothing alongside locally named Hellswamp guard variants. Calleil Order and Golden Sea Pirate packs belong to separate enemy groups.',
        'local': [712, 913, 1025], 'shared': [1175], 'enemies': [1008, 1016, 274, 275],
        'caution': 'Calleil robes are reused in other zones and orders; the specific named wearer matters.'},
    'Karkasse Ridgelands': {
        'reading': 'Region D clothing links this zone to a wider western forest wardrobe, while the named Dragon Hunter packs are a more specific local group signal.',
        'local': [715, 680, 998, 974], 'shared': [1175, 1077], 'enemies': [1394],
        'caution': 'The Crimson Watch is a travelling Aurorian group, not evidence of a native Karkasse civilian style.'},
    'Lilyut Hills': {
        'reading': 'Region F villagers and local leaders share a western clothing family with neighbouring zones. Children of Ipnya and Dahuta cultists are distinct organisations.',
        'local': [1241, 1238, 1240, 1273], 'shared': [1175], 'enemies': [207, 269, 69, 70],
        'caution': 'Dahuta cult and Bear Mountain bandit outfits represent enemy groups, not ordinary villagers.'},
    'Perinoor Ruins': {
        'reading': 'Region B and individually named B packs dominate the placed humanoid evidence. Several are concentrated here, but that alone does not establish an exclusive cultural origin.',
        'local': [828, 554, 565, 573], 'shared': [1175], 'enemies': [934, 553, 1394],
        'caution': 'Preservationists and hostile spirits must be separated from the broader Region B civilian wardrobe.'},
    'Rookborne Basin': {
        'reading': 'Region C village, hunter and dervish clothing links Rookborne to the plains family. Arcane Academy packs indicate a separate institution with hostile members.',
        'local': [866, 868, 1145, 834], 'shared': [1175], 'enemies': [911, 907, 910, 914],
        'caution': 'An academy title is not itself proof of hostility. The examples are selected from hostile-faction NPC definitions.'},
    'Sanddeep': {
        'reading': 'Region A urban and worker packs form the main shared baseline. Swimsuits, sailors and visiting houses are additional contexts, not proof of a single local dress code.',
        'local': [540, 457, 190, 421], 'shared': [1175], 'enemies': [1012, 1414, 1267, 1268],
        'caution': 'Beachwear may reflect an activity or event. Calleil and pirate clothing can be seen outside Sanddeep.'},
    'Silent Forest': {
        'reading': 'Region P villagers, hunters and explorers provide the main shared wardrobe. Erik School and Shadowhawk appearances are separate story or enemy contexts.',
        'local': [773, 762, 766], 'shared': [1175], 'enemies': [813, 724, 181],
        'caution': 'Returned and Shadowhawk packs appear across several zones; individual NPC roles can differ.'},
    'Solis Headlands': {
        'reading': 'Region E guard, soldier and village clothing is well represented and connects Solis to nearby eastern zones. Windwhip and Blacksail are distinct group signals.',
        'local': [410, 418, 509, 519], 'shared': [1175, 383], 'enemies': [1322, 1324, 1149],
        'caution': 'The Windwhip pack has friendly and hostile wearers. Cat and puppy loungewear occurrences are not treated as a regional style.'},
    'Tigerspine Mountains': {
        'reading': 'Region E craftspeople, villagers and hunters continue the eastern regional family. Shadowhawk and Windwhip packs recur across several zones.',
        'local': [429, 519, 461], 'shared': [1175, 383, 604], 'enemies': [895, 898],
        'caution': 'The Salphira packs are group and story evidence; a single named occurrence does not make them Tigerspine-exclusive.'},
    'Two Crowns': {
        'reading': 'Region A commoners, guards, servants and middle-class outfits are prominent. The named Ezna Royal Guard and serf packs add role-specific identities.',
        'local': [1502, 507, 427, 314, 304], 'shared': [1175], 'enemies': [1067, 292, 274],
        'caution': 'House and class labels in pack names describe roles in the source data, not a complete social map.'},
    'Villanelle': {
        'reading': 'Region Q garrison, laborer, hunter and middle-class sets dominate the local humanoid evidence. Windwhip and Astra clothing are shared groups rather than zone-only styles.',
        'local': [1516, 1328, 1344, 1519], 'shared': [1175, 383], 'enemies': [398, 1149],
        'caution': 'Astra and Shadowhawk outfits can occur on different story sides. Assess the wearer and faction rather than assuming all wearers are enemies.'},
    'Ynystere': {
        'reading': 'Region P soldiers, villagers and noble households form a broad regional base. The large named Dolmen priest cluster and Malika clothing are separate group signals.',
        'local': [159, 712, 773, 141, 1500], 'shared': [1175], 'enemies': [15, 22, 142],
        'caution': 'The same regional and tribal packs may be used by hostile story variants. Bloodhands are also present in western zones.'},
    'Ahnimar': {
        'reading': 'The indexed humanoid placements mainly show services and a cluster of fans, not enough evidence to establish a civilian wardrobe for Ahnimar.',
        'local': [], 'shared': [1175, 1184, 230], 'enemies': [],
        'caution': 'Fan and festival appearances reuse Region Q clothing. Do not treat that event cluster as the resident culture.'},
    'Arcadian Sea': {
        'reading': 'A sea-area index gathers scattered priests, guards and named travellers. These are points of service or story, not one local settlement wardrobe.',
        'local': [], 'shared': [230, 1407, 1070], 'enemies': [],
        'caution': 'A named traveller such as Lucius Quinto is not evidence that his outfit originated at sea.'},
    'Aubre Cradle': {
        'reading': 'Aubre shares Airain Rock dwarf resident and guard packs, with factory workers, engineers and priests providing more specific local roles.',
        'local': [1910, 1944, 1981, 1978, 1973], 'shared': [1175], 'enemies': [398],
        'caution': 'The Hidden Wing enemies use an Astra pack also seen in other zones and contexts.'},
    'Calmlands': {
        'reading': 'The placed humanoids are mostly territory services, researchers and faction representatives. There is too little evidence for a distinct local civilian costume.',
        'local': [], 'shared': [1652, 1153, 1077, 230], 'enemies': [],
        'caution': 'A cluster wearing Crimson Watch cloaks has event-like character names. It should not outweigh the ordinary service records.'},
    'Castaway Strait': {
        'reading': 'The indexed humanoid sample consists of a few named individuals and a priest. Their clothing provides story references, not a reliable strait-wide culture.',
        'local': [128, 129, 130], 'shared': [230], 'enemies': [],
        'caution': 'One placement per named individual is weak evidence of regional ownership.'},
    'Diamond Shores': {
        'reading': 'This is a meeting point for Nui\'s Shield, Crimson Watch, Ayanad and multiple alliance service outfits. The evidence supports a mixed outpost more than one civilian culture.',
        'local': [1582, 1622], 'shared': [1077, 1652, 230], 'enemies': [1050, 1051, 234, 235],
        'caution': 'Idol school uniforms, seasonal costumes and animal pajamas appear in placements. They are not used as local style evidence.'},
    'Eastern Hiram Mountains': {
        'reading': 'Named Hiram clothing and Miroir service packs give this area a more specific mountain identity than the widely shared Brotherhood services.',
        'local': [2137, 2138, 2140, 1073, 2173], 'shared': [1175, 230], 'enemies': [1050],
        'caution': 'The same Hiram pack can be used by both ordinary and corrupted story variants.'},
    'Evening Botanica': {
        'reading': 'The small indexed sample contains Ayanad disciples and a priest. It does not establish an independent civilian culture.',
        'local': [1607, 1622], 'shared': [230], 'enemies': [],
        'caution': 'This is a small instance-like location. Disciples can recur in other library spaces.'},
    'Exeloch': {
        'reading': 'Crimson Watch personnel and shared merchants dominate this small humanoid sample. The merchant mix is not evidence of a unique Exeloch wardrobe.',
        'local': [1077], 'shared': [1652, 976, 977, 230], 'enemies': [],
        'caution': 'Recruiters and shared merchants travel. Sparse placements cannot prove local cultural origin.'},
    'Garden of the Gods': {
        'reading': 'The indexed humanoid group is dominated by Shadowhawk appearances, including a Garden-labelled variant. Treat this as a group and story presence.',
        'local': [2297], 'shared': [1149, 560, 604], 'enemies': [1149, 560, 604],
        'caution': 'Shadowhawk packs have friendly or hostile wearers in different scenes; this card identifies the Garden examples separately.'},
    'Golden Ruins': {
        'reading': 'The strongest named humanoid presence is the Crimson Watch, with shared outpost services and hostile Aust followers. It is not enough to infer a native civilian style.',
        'local': [1077], 'shared': [230], 'enemies': [1050, 1051, 1058],
        'caution': 'The Watch is a wider Aurorian organisation. Its occurrence is not exclusive to this zone.'},
    'Great Prairie of the West': {
        'reading': 'Windwhip clothing is the standout named group, backed by a small Region C plains-clothing presence. The two are related observations, not proof of a single uniform.',
        'local': [383, 795, 863], 'shared': [230], 'enemies': [2380, 2386],
        'caution': 'Windwhip appears in several eastern zones; hostile Aust followers are a separate group.'},
    'Heedmar': {
        'reading': 'Territory services and researchers are the reliable repeated signals. The remaining large character cluster resembles an event or cross-server display rather than a settlement.',
        'local': [], 'shared': [1652, 1153, 230], 'enemies': [],
        'caution': 'Mistsong-labelled clothing is assigned to cross-server named NPCs here. Do not count it as a Heedmar native style.'},
    'Introspect Path': {
        'reading': 'A small Ayanad disciple cluster and common priest are the only clear humanoid clothing signals in this index.',
        'local': [1622, 1607], 'shared': [230], 'enemies': [],
        'caution': 'Repeated named story placements are not independent proof of a local population.'},
    'Ipnya Ridge': {
        'reading': 'Region D merchants and Crimson Watch personnel make up the main observed humanoid sample. These are shared services and an organisation, not a proven local wardrobe.',
        'local': [987, 967, 983], 'shared': [1077, 230], 'enemies': [],
        'caution': 'Region D merchant packs also occur in forest and other zones; the Watch ranges across Auroria.'},
    'Marcala': {
        'reading': 'A small mix of territory researchers, guards and merchants is indexed. There is no strong distinctive civilian costume signal.',
        'local': [], 'shared': [1652, 532, 230], 'enemies': [],
        'caution': 'Territory infrastructure and generic guard appearances are shared across zones.'},
    'Miroir Tundra': {
        'reading': 'Most identified humanoids in this sample are service or activity NPCs. A Miroir-labelled stablehand pack and Dolmen priest variant are observations, not a full tundra wardrobe.',
        'local': [1069], 'shared': [160, 230, 512], 'enemies': [],
        'caution': 'Festival managers, base managers and tourists can wear outfits unrelated to ordinary local culture.'},
    'Mistmerrow': {
        'reading': 'Crimson Watch cloth and plate variants are the recognisable group signature in this small battle-area sample.',
        'local': [1077, 1162], 'shared': [230], 'enemies': [],
        'caution': 'The Watch is deployed in many zones. Battle characters should not be read as ordinary local residents.'},
    'Mysthrane Gorge': {
        'reading': 'Crimson Watch and Warborn light battle clothing are the clearest named group appearances, alongside explorers in shared regional dress.',
        'local': [1806], 'shared': [1077, 485, 230], 'enemies': [],
        'caution': 'A travelling group or explorer does not establish that a style originated in the gorge.'},
    'Nuimari': {
        'reading': 'The dependable humanoid evidence is a mixture of territory services, researchers and Crimson Watch personnel, not a clear civilian wardrobe.',
        'local': [], 'shared': [1652, 1077, 1153, 230], 'enemies': [],
        'caution': 'Mistsong-labelled outfits occur on cross-server named characters; do not use them as ordinary Nuimari dress.'},
    "Queen's Chamber": {
        'reading': 'The sparse sample contains Warborn Burnt Castle and demon-army variants, indicating a story-specific setting rather than a broad civilian culture.',
        'local': [1838, 1850, 1851, 1852, 1853], 'shared': [], 'enemies': [],
        'caution': 'The index does not establish enemy alignment for these entries. Possession and story state require separate review.'},
    'Reedwind': {
        'reading': 'Crimson Watch cloth and plate variants dominate the small humanoid sample. The rest are mostly widely shared guards and services.',
        'local': [1077, 1162], 'shared': [230], 'enemies': [],
        'caution': 'This describes an Aurorian group presence, not an exclusive native clothing tradition.'},
    'Rokhala Mountains': {
        'reading': 'The humanoid placements are chiefly Region P merchant and stablehand variants. They demonstrate imported or shared services, not enough to establish a complete mountain culture.',
        'local': [720], 'shared': [725, 726, 728, 230], 'enemies': [],
        'caution': 'Merchant-heavy samples can distort apparent local culture. Check residents and story placements before drawing stronger conclusions.'},
    'Stormraw Sound': {
        'reading': 'Pirate clothing is the strongest named humanoid signal, with several pirate-role packs. This is a group-focused view of the sound rather than a civilian baseline.',
        'local': [196, 1567], 'shared': [1652, 230], 'enemies': [67, 177, 333, 2323],
        'caution': 'Pirate-labelled clothing occurs on both bystanders and hostile NPCs. Character and faction context matters.'},
    'Sunbite Wilds': {
        'reading': 'Named Warborn Freestorm, worker and construction outfits create a strong local set of roles, alongside Warborn-specific merchants.',
        'local': [1801, 1820, 1823, 1824, 1830], 'shared': [1881, 1887, 1175], 'enemies': [],
        'caution': 'Warborn service and work outfits are distinct roles; avoid treating a single pack as the whole culture.'},
    'Sungold Fields': {
        'reading': 'Crimson Watch and mixed regional merchants dominate the indexed humanoid sample. Their presence suggests an outpost and shared services, not an exclusive local look.',
        'local': [1077], 'shared': [1652, 977, 1219, 230], 'enemies': [1257, 1258],
        'caution': 'The two named hostile characters are individual story examples, not proof of a Sungold gang wardrobe.'},
    'Sunspeck Sea': {
        'reading': 'The indexed humanoids combine merchants, sailors and named seafarers. Those roles cross zones and do not imply a unified sea-region costume.',
        'local': [422, 49], 'shared': [966, 967, 230], 'enemies': [],
        'caution': 'A ship crew or named captain can travel; do not equate their clothing with a permanent local settlement.'},
    'Verdant Skychamber': {
        'reading': 'The indexed humanoid evidence is a small Ayanad disciple cluster plus a common priest, rather than a broad civilian sample.',
        'local': [1622, 1607], 'shared': [230], 'enemies': [],
        'caution': 'Repeated named story placements and library outfits do not establish a unique regional culture.'},
    'Western Hiram Mountains': {
        'reading': 'Hiram clothing variants on guards, scouts and overseers are the clearest named mountain styles. Blue Salt and Crimson Watch outfits are wider shared services and groups.',
        'local': [2137, 2138, 2129, 2130, 2131], 'shared': [1175, 1077], 'enemies': [],
        'caution': 'Hiram packs also appear in the eastern mountains. They are shared across the mountain region.'},
    'Whalesong Harbor': {
        'reading': 'Crimson Watch personnel and merchants from several regional pack families make the harbor a mixed outpost in this sample.',
        'local': [1077], 'shared': [294, 1274, 977, 230], 'enemies': [1058, 1050, 1051],
        'caution': 'The Aust followers are a separate hostile group; merchant outfits are not exclusive to the harbor.'},
}
