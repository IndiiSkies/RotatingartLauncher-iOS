using RotatingArtLauncher;
static void Check(bool value,string message){if(!value)throw new Exception(message);}
var tap=new InventoryPress(1000,50,50);tap.Update(1499);
Check(!tap.RightClick&&tap.TapOnRelease&&!tap.Dragging,"short tap must remain left-click");
var hold=new InventoryPress(1000,50,50);hold.Move(55,54,10);hold.Update(1500);
Check(hold.RightClick&&!hold.TapOnRelease&&!hold.Dragging,"stationary long press must be right-click only");
Check(!hold.Move(80,80,11)&&hold.RightClick,"recognized right-click must not turn into left drag");
var drag=new InventoryPress(1000,50,50);Check(drag.Move(70,50,100),"movement must begin drag");
drag.Update(2000);Check(!drag.RightClick&&!drag.TapOnRelease,"drag must never become long press or a release tap");
Check(!drag.FollowDrag(100)&&drag.FollowDrag(101),"drag must start at original slot for one rendered frame");
drag.Move(50,50,102);drag.Update(3000);Check(drag.Dragging&&!drag.RightClick,"returning to origin must not rearm right-click");
var delayed=new InventoryPress(1000,50,50);delayed.Update(1700);
Check(delayed.RightClick&&!delayed.RightClickObserved&&!delayed.TapOnRelease,"delayed timer must permit a right-click pulse at release");
Console.WriteLine("PASS: short tap, long press, touch jitter, drag cancellation, and drag frame ordering");
