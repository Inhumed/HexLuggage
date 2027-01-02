# Changes

## 1.0.2, 2027-01-02
- Suggests fewer wrong products. A part for another program, such as "git for jenkins", is a product of its own now, and its holes don't count for
  an app with the same name. The same name of another maker isn't ticked, and comes right after the ticked ones.
- Ticks "Teams by Microsoft" for the app Microsoft Teams.
- **Look at the links that you made with an older version.** To see one again, select the package and choose **Package > Plugins > Link to the CVE list**.

## 1.0.1, 2027-01-01
- Deletes answers of the list that are older than 12 hours. Version 1.0.0 stopped using them, but kept the files.

## 1.0.0, 2027-01-01
- First version. Connects to services.nvd.nist.gov and www.cisa.gov, and sends the words that you approve for each product. Keeps a link with
  each package, and supplies numbers about security holes to other plugins.
