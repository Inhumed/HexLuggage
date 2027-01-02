# 0024. Tickets go through Jira's own interface, with a token that is asked for each time

- **Date:** 2027-01-01
- **Status:** Accepted

## Context
An app that is out of date should get one ticket, and not one from every packager and every run. The tool stores no secrets.

## Decision
- The plugin uses the interface of Jira Service Management Cloud, so it knows the number of each ticket and can search first.
- It asks for the person's token each time, in a small window of its own, because the tool's pages have no field that hides what is entered. The
  token only stays in memory. It comes from one exchangeable part (`ITokenSource`), so a stored one for a service account can come later, with
  its own decision.
- One address, that of the request form, tells it the site, the service project and the kind of request. The token goes only to a site under
  `atlassian.net` and to `api.atlassian.com`, and never follows to another address.
- Three things prevent a second ticket: the number saved with the published version, a list in the person's Windows profile that is written right
  before and after each ticket, and a search by the start of the title.
- It never closes a ticket.
- The window takes its styles and colors from the wizard's own files, so there is no second copy of them.

## Alternatives considered
- **Email to the service project:** no token, but the tool never learns the number, so it can't find or update the ticket.
- **Atlassian's sign-in for programs (OAuth):** needs a secret inside our program.
- **A link that opens a filled-in form:** doesn't work on portals that use Atlassian's Forms.
- **The token in a setting:** the settings are plain text, and some count for everybody.

## Consequences
- A person has to be there, so tickets can't be made on a schedule.
- Each packager needs an Atlassian account and a token.
- A form with other required fields doesn't work.
