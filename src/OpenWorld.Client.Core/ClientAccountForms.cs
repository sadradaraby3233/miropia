using OpenWorld.Engine.Audio;
using OpenWorld.Engine.Forms;
using OpenWorld.Server;

namespace OpenWorld.Client;

public static class ClientAccountForms
{
    public static Credentials? SignIn(IClientPresentation host, SpeechOutput speech, Action pump, string presetName = "", bool echoCharacters = true)
    {
        var form = new AudioForm(speech) { Title = "Sign in", EchoCharacters = echoCharacters };
        EditControl name = form.AddEdit("Account name", presetName);
        EditControl pass = form.AddEdit("Password", masked: true);
        ButtonControl signIn = form.AddButton("Sign in", isDefault: true);
        ButtonControl cancel = form.AddButton("Cancel", isCancel: true);
        host.RunForm(form, pump);
        if (form.Cancelled || form.Pressed != signIn) return null;
        if (name.Text.Length == 0) { form.Complain(name, "Type your account name."); return SignInRetry(host, form, pump, name, pass, signIn, cancel); }
        return new Credentials(name.Text, pass.Text, "", 0, 0, 0);
    }

    // One retry loop kept explicit so validation focus behaviour is testable in spirit:
    // after a complaint the same form reopens on the offending field.
    private static Credentials? SignInRetry(IClientPresentation host, AudioForm form, Action pump, EditControl name, EditControl pass, ButtonControl signIn, ButtonControl cancel)
    {
        form.ResetOutcome();
        form.Focus(name);
        host.RunForm(form, pump);
        if (form.Cancelled || form.Pressed != signIn) return null;
        if (name.Text.Length == 0 || pass.Text.Length == 0)
        {
            form.Complain(name.Text.Length == 0 ? name : pass, "Both the account name and the password are needed.");
            return null;
        }
        return new Credentials(name.Text, pass.Text, "", 0, 0, 0);
    }

    private static readonly string[] MonthNames =
        { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };

    public static Credentials? Create(IClientPresentation host, SpeechOutput speech, Action pump, bool echoCharacters = true)
    {
        var form = new AudioForm(speech) { Title = "Create account", EchoCharacters = echoCharacters };
        EditControl name = form.AddEdit("Account name", maxLength: PlayerName.Max);
        EditControl email = form.AddEdit("Email address");
        EditControl pass = form.AddEdit("Password", masked: true);
        EditControl confirm = form.AddEdit("Confirm password", masked: true);
        ListControl day = form.AddList("Day of birth");
        ListControl month = form.AddList("Month of birth", MonthNames);
        int thisYear = DateTime.Today.Year;
        // Oldest plausible player down to the youngest allowed (13).
        var years = Enumerable.Range(thisYear - 120, 108).Reverse().Select(y => y.ToString()).ToList();
        ListControl year = form.AddList("Year of birth", years);
        CheckBoxControl rules = form.AddCheckBox("I agree to the rules");
        ButtonControl create = form.AddButton("Create account", isDefault: true);
        ButtonControl cancel = form.AddButton("Cancel", isCancel: true);

        void RebuildDays()
        {
            int m = month.SelectedIndex + 1;
            int y = int.Parse(year.SelectedItem.Length > 0 ? year.SelectedItem : thisYear.ToString());
            int days = DateTime.DaysInMonth(y, Math.Clamp(m, 1, 12));
            int keep = Math.Min(day.SelectedIndex, days - 1);
            day.Items.Clear();
            for (int d = 1; d <= days; d++) day.Items.Add(d.ToString());
            day.SelectedIndex = Math.Max(0, keep);
        }
        RebuildDays();
        form.SelectionChanged += list => { if (list == month || list == year) RebuildDays(); };

        while (true)
        {
            host.RunForm(form, pump);
            if (form.Cancelled || form.Pressed == cancel) return null;
            if (form.Pressed != create) return null;
            if (!PlayerName.Valid(name.Text)) { form.Complain(name, "Names are 3 to 20 characters: letters, numbers, underscore or dash."); form.ResetOutcome(); continue; }
            if (!email.Text.Contains('@') || !email.Text.Contains('.')) { form.Complain(email, "That email does not look right."); form.ResetOutcome(); continue; }
            if (pass.Text.Length < 8) { form.Complain(pass, "Passwords are at least 8 characters."); form.ResetOutcome(); continue; }
            if (pass.Text != confirm.Text) { form.Complain(confirm, "The passwords do not match."); form.ResetOutcome(); continue; }
            if (!rules.Checked) { form.Complain(rules, "Tick the rules box to continue."); form.ResetOutcome(); continue; }
            return new Credentials(name.Text, pass.Text, email.Text,
                int.Parse(year.SelectedItem), month.SelectedIndex + 1, day.SelectedIndex + 1);
        }
    }


}
