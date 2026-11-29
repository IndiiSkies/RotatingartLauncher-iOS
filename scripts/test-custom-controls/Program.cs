using RotatingArtLauncher;
static void Check(bool pass,string message){if(!pass)throw new Exception(message);}
var keys=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase){["Left Ctrl"]=224,["Left Shift"]=225,["Left Alt"]=226,["Left GUI"]=227,["R"]=21,["1"]=30,["F12"]=69,["Escape"]=41,["Tab"]=43,["Left"]=80,["Mouse Right"]=-3,["="]=46};
int Parse(string name)=>keys.GetValueOrDefault(name);
Check(Hotkey.Parse("R",Parse).SequenceEqual(new[]{21}),"plain R must not require or emit modifiers");
Check(Hotkey.Parse("1",Parse).SequenceEqual(new[]{30}),"number keys must work alone");
Check(Hotkey.Parse("Ctrl+Shift+R",Parse).SequenceEqual(new[]{224,225,21}),"modifier chord not preserved");
Check(Hotkey.Parse("Command+F12",Parse).SequenceEqual(new[]{227,69}),"special key alias failed");
Check(Hotkey.Parse("Ctrl+Ctrl+R",Parse).SequenceEqual(new[]{224,21}),"duplicate key emitted");
Check(Hotkey.Parse("Mouse Right",Parse).SequenceEqual(new[]{-3}),"mouse button lost");
Check(Hotkey.Parse("Plus",Parse).SequenceEqual(new[]{225,46}),"Plus must emit Shift and equals");
foreach(var invalid in new[]{"", "Ctrl++R", "Unknown"}){try{Hotkey.Parse(invalid,Parse);throw new Exception("invalid binding accepted");}catch(FormatException){}}
var item=new ControlPlacement{Id="custom:test",Label="Dash",Binding="Ctrl+R",X=.8,Y=.7,Custom=true};
var restored=CustomControls.Read(CustomControls.Write(new[]{item})).Single();Check(restored==item,"saved custom keybind did not round-trip");
restored.Hidden=true;Check(CustomControls.Read(CustomControls.Write(new[]{restored})).Single().Hidden,"removal did not persist");
Check(CustomControls.Read("{bad").Count==0,"damaged controls file crashed loading");
Check(CustomControls.Read("[{\"Id\":\"a\",\"X\":-1,\"Y\":2},{\"Id\":\"a\",\"Binding\":null}]").Count==1,"duplicate IDs were not resolved");
foreach(var bounds in new[]{(414d,896d),(896d,414d),(1024d,768d)}){
 var c=CustomControls.Center(item,20,30,bounds.Item1-40,bounds.Item2-60,56,56);
 var n=CustomControls.Normalize(c.X,c.Y,20,30,bounds.Item1-40,bounds.Item2-60,56,56);
 Check(Math.Abs(n.X-item.X)<1e-10&&Math.Abs(n.Y-item.Y)<1e-10,"normalized position did not round-trip");
 Check(c.X>=48&&c.X<=bounds.Item1-48&&c.Y>=58&&c.Y<=bounds.Item2-58,"control escaped safe area");
}
Console.WriteLine("PASS: hotkey chords, special keys, invalid input, persistence, removal and rotation-safe placement");
