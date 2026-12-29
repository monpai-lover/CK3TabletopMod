namespace CK3TabletopMod
{
    // A local in one invocation of calcPossibleBuildings. Never retain a
    // budget across build attempts. A damaged or captured store can change
    // its usability without a resource transaction or a version increment.
    internal struct ResidentMaterials
    {
        City owner;
        int revision, known;
        int wood, metals, stone, gold;

        internal bool Enough(City city,ConstructionCost price)
        {
            int v=city.getStorageVersion();
            if(owner!=city || v!=revision)
            {
                known=0;
                owner=city;
                revision=v;
            }
            // Preserve the stock short circuit. Many towns run out of wood
            // before they need any of the other three inventories.
            if(known<1){wood=city.amount_wood;known=1;}
            if(wood<price.wood)return false;
            if(known<2){metals=city.amount_common_metals;known=2;}
            if(metals<price.common_metals)return false;
            if(known<3){stone=city.amount_stone;known=3;}
            if(stone<price.stone)return false;
            if(known<4){gold=city.amount_gold;known=4;}
            return gold>=price.gold;
        }
    }
}
