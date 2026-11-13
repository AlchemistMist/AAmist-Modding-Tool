"""Reviewed cross-zone outfit comparisons for the NPC culture atlas."""
GROUPS = {
    'Blue Salt Brotherhood': {
        'category': 'GROUP',
        'reading': 'The Brotherhood has several named colours and roles, including community managers, trainers and fishers. Its wide distribution makes it a cross-zone organisation, not a marker of any one zone.',
        'caution': 'Pack names identify the costume family. A character can reuse the outfit without a confirmed organisational affiliation.',
        'packs': [1175, 1184, 739, 512, 321, 1536, 1537, 1538]},
    'Crimson Watch': {
        'category': 'FACTION AND GROUP',
        'reading': 'Cloth and plate Watch variants occur across Aurorian outposts. They are useful group identifiers but are weak evidence for the underlying local civilian culture.',
        'caution': 'The cloak pack includes event-like or cross-server character names; its distribution should not be read as normal Watch deployment.',
        'packs': [1077, 1162, 2083, 1717]},
    'Dahuta Cult': {
        'category': 'ENEMY GROUP',
        'reading': 'Named cloth and leather cultist packs connect hostile cult characters across several zones. Different cuts represent group roles rather than separate zone cultures.',
        'caution': 'Some packs are reused by story characters or other wearers. Confirm faction and NPC identity before treating an individual as hostile.',
        'packs': [120, 207, 213, 122, 209, 269, 1610]},
    'Bloodhands': {
        'category': 'ENEMY GROUP',
        'reading': 'Bloodhands A, B and C variants recur across western zones, with individually named commanders. The set is a gang identity that travels across local style boundaries.',
        'caution': 'A pack can be assigned to captives, corpses or individual story characters as well as active gang members.',
        'packs': [15, 18, 22, 19, 628, 186]},
    'Shadowhawk': {
        'category': 'FACTION AND GROUP',
        'reading': 'Armor, hood and mask variants identify a recurring Shadowhawk wardrobe. Examples span several eastern zones and the Garden of the Gods.',
        'caution': 'Some wearers are allies, others are enemies or story variants. The outfit alone does not determine alignment.',
        'packs': [560, 604, 1149, 181, 2297, 1147]},
    'Western Gangs': {
        'category': 'ENEMY GROUPS',
        'reading': 'Four Fingers and Blackbeard have separately named outfit families. Their strong local concentration in this sample should not be confused with the broader Region F civilian wardrobe.',
        'caution': 'These are selected gang examples, not a complete catalogue of every bandit in each zone.',
        'packs': [23, 25, 29, 33, 36, 98, 100, 106]},
    'Pirate Crews': {
        'category': 'GROUPS',
        'reading': 'Golden Sea and Blacksail pack families distinguish crew and officer roles. Pirate-labelled clothing occurs in several coastal and maritime places.',
        'caution': 'Pirate bystanders, allies and enemies may share clothing. The crew name and individual faction are more useful than aggression alone.',
        'packs': [274, 275, 276, 1322, 1324, 1323, 1325, 1326]},
    'Noble Houses and Windwhip': {
        'category': 'FACTIONS AND GROUPS',
        'reading': 'Wyrdwind, Noryette, Trieste and Windwhip packs show how named houses and groups cut across regional clothing families.',
        'caution': 'These are distinct organisations grouped for comparison, not one faction or a claim that all members share the same politics.',
        'packs': [192, 763, 313, 189, 194, 190, 383, 1321]},
    'Vendors and Common Services': {
        'category': 'SHARED ROLES',
        'reading': 'A vendor role can have several regional costumes: compare Region A, C, D, E, F and P merchants. Nui priests and community managers are especially widespread service signals.',
        'caution': 'Merchant concentration is affected by repeated service NPC definitions. It is not a census and should not outweigh local civilians or enemies.',
        'packs': [248, 845, 977, 483, 1230, 1274, 230, 1175]},
    'Story Characters and Travellers': {
        'category': 'STORY',
        'reading': 'Named individual packs can follow characters between places. Lucius Quinto, Morpheus and Rangora are examples of why a costume appearing in a zone is not necessarily native to it.',
        'caution': 'Some named packs are reused by unrelated NPCs, and cinema placements are excluded. Locations listed are world placements, not a complete story itinerary.',
        'packs': [1070, 2323, 173, 1063, 1072, 1296]},
    'Festival and Event Costumes': {
        'category': 'EVENT EXCEPTIONS',
        'reading': 'Seasonal, promotional and activity outfits can appear inside ordinary zone placement trees. These examples explain why a raw outfit count can mislead a cultural reading.',
        'caution': 'Event labels are clues, not a complete event classifier. Event characters can also reuse otherwise ordinary regional or group packs.',
        'packs': [1161, 1379, 1645, 1603, 1386, 2070, 2123, 2124]},
}
