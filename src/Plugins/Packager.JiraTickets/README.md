# Jira tickets

Makes one ticket in Jira Service Management for each app that is out of date, and never a second one for the same version.

## What it does
1. It lists the packages with a newer version, from what Version check, CVE lookup and App discovery found. The ones with a security fix come
   first and are ticked.
2. You choose, and then see the exact text of every ticket.
3. A small window asks for your Jira token. It is used once and kept nowhere.
4. For each app it searches Jira for an open ticket first. Only where there is none, it makes one.

| It finds | It does |
|---|---|
| No ticket | Makes one, such as "[Sample.App] Update 1.2 to 1.3" |
| Your ticket for an older version, still open | Adds a comment about the newer version |
| Your ticket for an older version, closed | Makes a new one |
| An open ticket that somebody else made | Makes none. Start it again to link that ticket, or to make a new one anyway |

After you published the new version, **Tell tickets that the new version is live** adds a comment. Closing the ticket stays your job.

## What it needs
- The packaging tool 0.4.0 or newer.
- **Jira Cloud** with a service project. Jira on a company's own servers (Data Center) doesn't work.
- A request form in its customer portal that only needs a summary and a description.
- An Atlassian account that may make requests there. To find the tickets of others, it usually has to be an agent of the project.
- At least one of the plugins Version check, CVE lookup or App discovery.

### Your token
Make it at [Atlassian](https://id.atlassian.com/manage-profile/security/api-tokens), and keep it in your password manager. It is valid for one
year at most. Best is **Create API token with scopes**, for Jira, with only these rights:
- `read:servicedesk-request`, to read the form
- `write:servicedesk-request`, to make tickets and comments
- `read:jira-work`, to search for open tickets

## How to use it
1. Open the request form in Jira's customer portal, and copy its address. It looks like
   `https://example.atlassian.net/servicedesk/customer/portal/1/group/2/create/3`.
2. **Plugins > Manage plugins,** in the settings of this plugin: enter that address, which counts for everybody, and your email address at
   Atlassian.
3. Start Version check or CVE lookup, so that their numbers are new.
4. **Plugins > Make tickets for outdated apps.** One run takes 39 apps.

It needs a person for the token, so it can't run on a schedule.

## What it reads, changes and sends
- **Reads:** the names, versions and download addresses of your packages, and the numbers of the three plugins.
- **Sends to Jira:** the app, both versions, how the newer one is known, the worst security hole, on how many PCs the app is, and the download
  address. Never the name of a PC or a user. Jira shows you as the one who asks.
- **Changes:** it makes tickets and comments, and saves their numbers with the published version. Everybody can read those. In your Windows
  profile it notes each ticket at once, so that Stop makes no second one.
- **Connects to:** your own site, `*.atlassian.net`, and `api.atlassian.com` for a token with limited rights.

## Messages
| Message | What to do |
|---|---|
| The settings are not complete | Copy the address of the form again. It needs `portal` and `create` in it |
| Jira doesn't accept the token | Check the email address, and whether the token is over its last day |
| Code 403 | The account may not make requests there, or the token lacks one of the three rights |
| Code 404 | The form is gone, or your account can't see it |
| The form asks for more than this plugin knows | Use another form, or let a Jira administrator make the other fields optional |
| No new ticket, because one is open | Start it again. Then you can link that ticket |
| Nobody knows whether Jira did it | Look in Jira for the newest ticket. The next run searches, too |
| That came from something in between | A web filter answered instead of Jira. Ask your network team about the two addresses |
| The list of made tickets is damaged | Look in Jira for your newest tickets, and then delete the file that it names |

## Known limits
- ⚠ **Nothing was tried with a real Jira yet.** The tests use a stand-in that answers as Atlassian's documentation says.
- A new ticket can take some minutes until a search finds it. Two packagers who make a ticket for the same app at the same moment can get two.
- The search finds a ticket by the start of its title, such as "[Sample.App]". A ticket with other words is not found.
- "Out of date" is only what the other plugins found. An app that none of them knows gets no ticket.

## Who helps
The team that gave you the packaging tool.
