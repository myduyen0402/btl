param([string]$BaseUrl = 'http://localhost:5282')
$ErrorActionPreference = 'Stop'
if (([uri]$BaseUrl).Host -notin @('localhost','127.0.0.1','::1')) { throw 'Use the local API.' }

function GetJobs([string]$filters) {
    Invoke-RestMethod "$BaseUrl/api/jobs?$filters" -TimeoutSec 15
}
function Require($condition, [string]$why) {
    if (-not $condition) { throw $why }
}
function EqIds($expected, $actual, [string]$label) {
    Require (($expected -join ',') -ceq ($actual -join ',')) "$label result differs from SQL."
    Write-Output "PASS: $label"
}
$connection = New-Object System.Data.SqlClient.SqlConnection 'Server=localhost;Database=JobPortalDb_3Layers;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=5;Application Name=JobPortalReadOnlySmoke'
try {
    $connection.Open()
    $sql = $connection.CreateCommand()
    $sql.CommandText = @'
SELECT j.JobId, j.Title, c.Name AS CompanyName, j.Description, j.Location, j.CategoryId,
       j.Level, j.JobType, j.SalaryMax, j.Deadline, j.CreatedAt
FROM dbo.Jobs j JOIN dbo.Companies c ON c.CompanyId=j.CompanyId
WHERE j.Status='Approved' AND j.IsDeleted=0 AND c.ApprovalStatus='Active' AND c.IsDeleted=0
  AND j.Deadline>=CAST(SWITCHOFFSET(SYSDATETIMEOFFSET(),'+07:00') AS date)
ORDER BY j.CreatedAt DESC, j.JobId DESC;

SELECT js.JobId, js.SkillId FROM dbo.JobSkills js JOIN dbo.Skills s ON s.SkillId=js.SkillId WHERE s.IsActive=1;
'@
    $reader = $sql.ExecuteReader()
    $jobs = @(while ($reader.Read()) {
        $row = [ordered]@{}
        for ($i = 0; $i -lt $reader.FieldCount; $i++) {
            $row[$reader.GetName($i)] = if ($reader.IsDBNull($i)) { $null } else { $reader.GetValue($i) }
        }
        [pscustomobject]$row
    })
    $null = $reader.NextResult()
    $skillMap = @{}
    while ($reader.Read()) {
        $id = $reader.GetInt32(0)
        if (-not $skillMap.ContainsKey($id)) { $skillMap[$id] = [System.Collections.Generic.List[int]]::new() }
        $skillMap[$id].Add($reader.GetInt32(1))
    }
    $reader.Dispose()
} finally { $connection.Dispose() }

Require ($jobs.Count -ge 2) 'Nạp dữ liệu mẫu Job Portal rồi chạy lại.'
$doc = Invoke-RestMethod "$BaseUrl/swagger/v1/swagger.json"
Require ($doc.paths.PSObject.Properties.Name -contains '/api/jobs') 'Thiếu GET /api/jobs trong Swagger.'
$basic = GetJobs ''
Require ($basic.totalItems -eq $jobs.Count -and $basic.total -eq $jobs.Count -and $basic.pageSize -eq 20 -and $basic.totalPages -eq [Math]::Ceiling($jobs.Count / 20)) 'Sai metadata phân trang.'
EqIds (@($jobs | Select-Object -First 20).JobId) $basic.items.jobId 'default paging and visibility'
$second = GetJobs 'page=2&pageSize=5'
EqIds (@($jobs | Select-Object -Skip 5 -First 5).JobId) $second.items.jobId 'page 2'
Write-Output "Số tin công khai đối chiếu: $($basic.totalItems)"

$first = $jobs[0]
$name = [uri]::EscapeDataString($first.CompanyName)
$company = GetJobs "pageSize=100&keyword=$name"
Require ($company.items.jobId -contains $first.JobId) 'Không tìm thấy theo tên công ty.'
$probe = $null
foreach ($job in $jobs) {
    if (-not $job.Description) { continue }
    foreach ($m in [regex]::Matches($job.Description,'[\p{L}\p{N}]{3,}(?: +[\p{L}\p{N}]{2,}){1,3}')) {
        $phrase = $m.Value
        $titleOrCompany = @($jobs | Where-Object {
            $_.Title.IndexOf($phrase, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or
            $_.CompanyName.IndexOf($phrase, [StringComparison]::OrdinalIgnoreCase) -ge 0
        })
        if ($titleOrCompany.Count -eq 0) {
            $probe = [pscustomobject]@{ Text=$phrase; JobId=$job.JobId; CategoryId=$job.CategoryId }
            break
        }
    }
    if ($probe) { break }
}
Require ($null -ne $probe) 'Không tìm thấy câu thử dành riêng cho mô tả trong dữ liệu mẫu.'
$term = [uri]::EscapeDataString($probe.Text)
$byDesc = GetJobs "pageSize=100&categoryId=$($probe.CategoryId)&keyword=$term"
Require ($byDesc.items.jobId -contains $probe.JobId) 'Không tìm thấy theo mô tả.'
Write-Output 'PASS: keyword in description only'

Write-Output 'PASS: keyword in company name'

$filters = "categoryId=$($first.CategoryId)&level=$($first.Level)&jobType=$($first.JobType)"
$expected = @($jobs | Where-Object { $_.CategoryId -eq $first.CategoryId -and $_.Level -eq $first.Level -and $_.JobType -eq $first.JobType })
$combined = GetJobs "$filters&pageSize=100"
Require ($combined.totalItems -eq $expected.Count) 'Sai số tin lọc kết hợp.'
EqIds (@($expected | Select-Object -First 100).JobId) $combined.items.jobId 'category, level and job type'
$salary = GetJobs 'minSalary=10000000&sort=salary&pageSize=100'
$expectedPay = @($jobs | Where-Object { $null -ne $_.SalaryMax -and $_.SalaryMax -ge 10000000 } | Sort-Object -Stable -Property SalaryMax -Descending)
EqIds (@($expectedPay | Select-Object -First 100).JobId) $salary.items.jobId 'salary threshold and ordering'
$deadline = GetJobs 'sort=deadline&pageSize=100'
$expectedDeadline = @($jobs | Sort-Object -Stable -Property Deadline)
EqIds (@($expectedDeadline | Select-Object -First 100).JobId) $deadline.items.jobId 'deadline ordering'
$candidate = $jobs | Where-Object { $skillMap[$_.JobId].Count -ge 2 } | Select-Object -First 1
Require ($null -ne $candidate) 'Dữ liệu mẫu chưa có tin mang hai kỹ năng đang hoạt động.'
$a,$b = $skillMap[$candidate.JobId] | Select-Object -First 2
foreach ($match in @('any','all')) {
    $actual = GetJobs "skillIds=$a&skillIds=$b&skillMatch=$match&pageSize=100"
    $expected = @($jobs | Where-Object {
        $x = $skillMap[$_.JobId] -contains $a
        $y = $skillMap[$_.JobId] -contains $b
        if ($match -eq 'any') { $x -or $y } else { $x -and $y }
    })
    Require ($actual.totalItems -eq $expected.Count) "Sai số tin khi lọc kỹ năng ($match)."
    EqIds (@($expected | Select-Object -First 100).JobId) $actual.items.jobId "multi-skills $match"
}
$nothing = GetJobs 'keyword=zzzzz-no-jobportal-seed-match'
Require ($nothing.totalItems -eq 0 -and $nothing.totalPages -eq 0 -and $nothing.items.Count -eq 0) 'Sai kết quả khi không có tin phù hợp.'
try { $null = GetJobs 'sort=unsupported'; throw 'Thiếu validation cho sort.' }
catch { if (!$_.Exception.Response -or [int]$_.Exception.Response.StatusCode -ne 400) { throw } }
Write-Output 'PASS: no results and HTTP 400'
