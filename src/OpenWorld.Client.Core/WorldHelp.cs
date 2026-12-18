namespace OpenWorld.Client;

/// <summary>Short, speakable controls for the current console client.
/// Keep these aligned with GameSession.HandleWorldKey.</summary>
public static class WorldHelp
{
    public static IReadOnlyList<(string Topic, string Text)> Topics { get; } = Array.AsReadOnly(new[]
    {
        ("Movement and orientation", "Up and Down move forward and backward. Left and Right turn. Q and D step sideways. W switches between walking and running. L describes where you are. C tells the game time. R sits and stands. Shift plus R describes what is ahead. Control plus Space jumps. Page Up and Page Down climb where possible. Escape leaves the world."),
        ("People, trade and chat", "P lists nearby people. Enter speaks to a nearby person. X opens trading, bartering or gifts. J opens the work journal. Slash opens chat. F5 changes the chat language. F1 lists players online. F4 turns player beacons on or off."),
        ("Nearby voices", "People can chat as they walk together. Their names and distance come before each line. Walk away or put a wall between you and the conversation to stop hearing it. Face someone up close to hear a greeting. People in the path of your bike may call out before you hit them."),
        ("Items, hands and cooking", "G picks up a nearby item. Shift G gathers from the ground. I opens your bag. Z uses your left-hand menu. T puts the two hands together for containers or recipes. Space uses an item, reads a sign or opens a reachable door. Find the crafting book in your house. Face it on the ground and press Space, or hold it with the other hand empty and press T."),
        ("Balancing on a ball", "Space kicks a nearby ball in front of you. Bumping the side of a ball rolls it. If you step onto one, listen for the balance cue and tap three different arrow keys within four seconds. If you miss, you fall and get back up after a moment."),
        ("Fractures and first aid", "H lists your health and fractures. A fractured arm weakens throws, and fractured ribs slow running. Fractures heal on their own. Hold the matching support and press Space to help it mend faster. The pharmacy sells supports and pills. Pills restore health, not bones."),
        ("Crafting fracture supports", "Open the crafting book to read the recipes. A leg brace uses wood and a sack; a head support uses clay and a sack. An arm splint uses wood and clay; a rib support uses two sacks. Hold one ingredient in each hand and press T."),
        ("Helping injured people", "If a bike or flying item of yours injures someone, get off the bike and free both hands. Press Enter beside them to carry them. At Eastgate General reception, press Enter to hand them over and pay 12 coins. If you can't pay, they'll still get care. Return to reception and press Enter to settle the bill. H lists outstanding patients and bills."),
        ("Packages and hospital work", "J opens your work journal. Browse an offer to hear where to start. Once accepted, J lists your next task and directions. Walk to each stop. Train on a mannequin first. For hospital work, pick up the requested supply at its station with an empty right hand, then use J or Space next to the patient or doctor. Sign off to get paid."),
        ("University and doctor work", "After training and one paid helper shift, open the university entry in J. Pick up the book at the library and read it. Pass the exam, walk to the university to collect your diploma, and hand it to hospital reception. That unlocks paid doctor cases."),
        ("Animals and the whistle", "A calls out nearby animals with condition, relative direction and distance as you walk. Shift plus A opens a picker; press Enter to follow an animal. F7 opens nearby animal interactions. Get beside it to offer food or water from your hands or bag, or attack. Some animals defend themselves. Hold a whistle and press Space to call a nearby dog. Animals can drink at the Eastgate civic plaza fountain."),
        ("Adopted dogs", "Alt plus P opens the pet menu. Stand beside a dog and choose Adopt in F7. Alt plus P checks needs and gives follow, stay, home and roam commands. Drop a bottle from your bag, or use Shift plus Enter on a mug in your bag to set it down with a serving of water. You can also lead your dog to the fountain. Roaming dogs look for water and may get food from the baker. Needs change while you are offline."),
        ("Landmarks", "F6 opens your private landmarks. Name and save the spot you are standing on, or choose a saved place to hear its distance and direction. That is a straight-line cue; you still walk around walls and find doors. The same menu lets you remove old landmarks."),
        ("Weather and seasons", "F10 reports the season, local weather, shelter and the next forecast. Rain sounds different under a roof. After rain, walk through puddles; running can make you slip. Snow changes footsteps and slows walking and cycling outside."),
        ("Help desk and staff", "F11 files private tickets and opens your replies. Wayfinders, Worldwrights and Keystones receive tickets. Use Alt plus D to build if you are a Worldwright, Developer or Keystone. Developers can also control live systems and keys."),
        ("Activities", "F12 opens the activity board. Browse a description and directions to its start. Check in at the requested places, choose a route, or deliver an item. Published changes take effect without a restart. If your route changes during a run, you go back to your start and receive half pay before retrying."),
        ("Following and status", "M lists things to follow, K lists places, and Y lists people. N reports what you are following. Shift N stops following. H gives health, S gives thirst, U gives hunger, and Shift W gives dirtiness and wetness. F2 gives server information and Shift plus F3 tests network delay. F3 turns keyboard sounds on or off."),
    });

    public static void Open(IClientPresentation screens, OpenWorld.Engine.Audio.WorldAudio audio, Action pump, Func<bool> keepOpen)
    {
        var labels = Topics.Select(x => x.Topic).Append("Learn the sounds").ToList();
        while (keepOpen())
        {
            int pick = screens.Choose("Controls. Choose a topic, or press Escape to return to the world.", labels, pump, keepOpen: keepOpen);
            if (pick < 0) return;
            if (pick == Topics.Count) LearnSounds.Open(screens, audio, pump, keepOpen);
            else if (pick == 0 && screens.UsesWindowsWorldControls)
                screens.Dlg("Up and Down move forward and back. Left and Right sidestep. Q and E turn in 45-degree steps. F checks facing. Hold Control plus Down to duck and let go to unduck. Control plus Space jumps. On a bike, Up pedals, Down brakes, and Q or E steers. W switches between walking and running. L describes where you are. Escape leaves the world.", pump);
            else if (pick == 0 && screens.UsesNativeChoices)
                screens.Dlg("Swipe with one finger to move relative to where you face. With two fingers, swipe up to jump, left or right to turn, or down and hold to duck. Lift a finger to unduck. Swipe with one finger again in midair to steer. On a bike, swipe up to pedal, down to brake, and with two fingers left or right to steer. Tap to use or hold with one finger to open Actions.", pump);
            else screens.Dlg(Topics[pick].Text, pump);
        }
    }
}
