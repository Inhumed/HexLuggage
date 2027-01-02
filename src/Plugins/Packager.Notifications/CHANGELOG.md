# Changes

## 1.0.2, 2027-01-01
- Stop during the sign-in closes Microsoft's window too, and nothing is sent. Before, it stayed open.

## 1.0.1, 2027-01-01
- Names the age of winget's list itself, when Version check knows it.

## 1.0.0, 2027-01-01
- First version. Connects to `graph.microsoft.com` to send the message, and to `login.microsoftonline.com` for the sign-in, both through your
  own work account. Needs the permission to send email as you (`Mail.Send`), and nothing else. Reads the numbers of CVE lookup, Version check
  and Log collector. Keeps in your Windows profile what it already sent, without names of people.
