SELECT DISTINCT Devices.DeviceName
FROM Devices
INNER JOIN CustInv_ObjType_LIST Live ON Devices.DeviceID = Live.DeviceID
WHERE Live.ATTR_LISTNAME = N'Test.Sample'
  AND Live.ATTR_LISTSTATUS = N'Validated'
ORDER BY Devices.DeviceName ASC
