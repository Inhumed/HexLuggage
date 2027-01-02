# CVE lookup

Looks up which of your published versions have known security holes (CVEs), and supplies them to the page Metrics.

## What it does
It asks two public lists of the US government: NVD about each product, and CISA about the holes that are attacked in real life. It compares
the answers with your live versions on your own PC.

## What it needs
- The packaging tool 0.4.0 or newer, and published packages. No sign-in, no key and no administrator rights.
- Internet access to `services.nvd.nist.gov` and `www.cisa.gov`. It uses your Windows proxy settings.

## How to use it
1. **Plugins > Link packages to the CVE list.** The lists have their own names for products, so somebody has to say once which one is meant.
   Check the words that will be sent, and empty those of a product that nobody outside should know about.
2. For each package, tick every name that means your product. One product often has several, and another one can have a similar name. For
   your own software, choose "It is on no public list". Check the maker too: "git by cygwin" isn't Git for Windows. An app can also be there under an
   earlier maker or the name of a person, and that one isn't always ticked. The link is kept with the package, for everybody, and also for its next versions.
3. **Plugins > Look up known security holes.** It shows first what it will send. With many packages it takes some minutes, because NVD
   allows one question every six seconds.
4. **Plugins > Metrics** shows the result. Nothing refreshes by itself.

To change a link, select the package and choose **Package > Plugins > Link to the CVE list**.

## What it reads, changes and sends
- **Reads:** the names and versions of your published packages.
- **Changes:** the link that it keeps with each package. It keeps NVD's answers for 12 hours in your Windows profile.
- **Sends:** the words that the page shows, such as "Notepad++", to NVD. Never a version, your own names for packages, or a name of a PC or a
  person. Both lists can see your company's internet address, as every website can.

## Messages
| Message | What to do |
|---|---|
| The list could not be asked | Check the internet connection, and whether your company lets this PC reach both addresses. Then start again |
| Part of the lookup was not done | The text names the packages that are missing. Start again later. What was found is kept for 12 hours |
| didn't answer with data | Something else answered, often a web filter of your company. Ask for both addresses to be allowed |
| refused with code 403 or 429 | Too many questions, maybe also from colleagues. It waited and tried twice. Start again later |
| The list doesn't have the linked names any more | Link the package again |
| Check by hand | The list doesn't say clearly whether your version has the hole. Open its page: `https://nvd.nist.gov/vuln/detail/` and the number |

## Known limits
- **"None found" is no promise.** A hole can be unknown, or not be on the list yet.
- **The lists can be wrong or incomplete.** NVD doesn't check every hole. Then only the maker's own data is there, and **Basis** says so.
- It looks at the product itself, not at parts inside it, such as a library that the product brings along.
- It leaves out holes that are only there on other systems, such as Android.
- For each package it supplies the five worst holes, with attacked ones first, and how many there are.
- A version such as "2020 spring" can't be compared. The page then says "Check by hand".

## Who helps
The team that gave you the packaging tool.
