// Scripts/Blocks/Multiblock/MultiblockRunner.cs — RETIRED
//
// Replaced by BlockSystemsRunner, which drives multiblock groups AND pipe
// networks from one place. They share the same dirty/flush discipline and the
// same failure mode (a construct merging or splitting without them noticing), so
// two runners would have meant two validation cadences and two places to forget.
//
// Safe to delete.
