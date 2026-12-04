/* Card catalog from Assets/Resources/CardLibrary.asset (read 2026-11-30).
   Used by the panel for pickers and validation. Re-export it if cards are added. */
(function (root) {
  var CARDS = [
    ["swordsman","Swordsman","army","rare",2],["heavy_knight","Heavy Knight","army","rare",4],
    ["greatsword_knight","Greatsword Knight","army","rare",4],["spearman","Spearman","army","rare",2],
    ["halberdier","Halberdier","army","rare",3],["axeman","Axeman","army","rare",2],
    ["mace_warrior","Mace Warrior","army","rare",3],["archer","Archer","army","rare",2],
    ["crossbowman","Crossbowman","army","rare",3],["rogue","Rogue","army","rare",3],
    ["king","King","army","rare",5],["wizard","Wizard","army","rare",4],["cleric","Cleric","army","rare",4],
    ["sword_cavalry","Sword Cavalry","army","legendary",3],["axe_cavalry","Axe Cavalry","army","legendary",3],
    ["lancer","Lancer","army","legendary",4],["horse_archer","Horse Archer","army","legendary",3],
    ["mounted_king","Mounted King","army","legendary",5],["mounted_wizard","Mounted Wizard","army","legendary",4],
    ["mounted_cleric","Mounted Cleric","army","legendary",4],["battering_ram","Battering Ram","army","legendary",5],
    ["ballista","Ballista","army","rare",5],["catapult","Catapult","army","rare",6],
    ["arrow_shower","Arrow Shower","power","rare",3],["fire_arrows","Fire Arrows","power","rare",2],
    ["big_fireball","Big Fireball","power","rare",4],["archer_tower","Archer Tower","power","rare",5],
    ["reinforcement_cart","Reinforcement Cart","power","rare",3],["wood_rolling","Wood Rolling","power","rare",2],
    ["steel_trap","Steel Trap","power","rare",2],["stone_shower","Stone Shower","power","rare",5],
    ["fence","Fence","power","rare",2],["shield_dome","Shield Dome","power","rare",4]
  ].map(function (c) { return { id: c[0], name: c[1], type: c[2], rarity: c[3], cost: c[4] }; });
  var api = { cards: CARDS, byId: {} };
  CARDS.forEach(function (c) { api.byId[c.id] = c; });
  if (typeof module === "object" && module.exports) module.exports = api; else root.KOS_CATALOG = api;
})(this);
