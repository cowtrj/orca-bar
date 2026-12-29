using System;

// Exercise exit/minimize without terminating or minimizing a user's Orca.
internal static class VisibilityTests
{
    static int checks;
    static void Expect(bool? expected, bool orca=false, bool minimized=false, bool own=false,
                       bool interacting=false, bool paused=false)
    {
        if (ForegroundFollow.Decide(orca,minimized,own,interacting,paused)!=expected)
            throw new Exception("Unexpected visibility at step "+(checks+1));
        checks++;
    }

    public static void Main()
    {
        Expect(false);                            // startup, no foreground Orca
        Expect(true,orca:true);
        Expect(false,orca:true,minimized:true);
        Expect(true,orca:true);                   // restore
        Expect(null,own:true);                    // our window keeps the last state
        Expect(null,interacting:true);            // taskbar takes focus during menu
        Expect(null,own:true,interacting:true);   // manager or editor
        Expect(null,orca:true,interacting:true);  // mouse capture
        Expect(false);                            // Orca gone after menu closes
        Expect(true,orca:true);                   // new foreground Orca
        Expect(false,orca:true,paused:true);      // explicit hide to tray
        Expect(false,own:true,paused:true);
        Expect(true,orca:true);                   // resume following
        Expect(false);                            // foreground switches or Orca exits
        Console.WriteLine("Visibility policy OK: "+checks+" checks");
    }
}
