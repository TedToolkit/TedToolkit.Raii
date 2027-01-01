param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference='Stop'
function Get-Change($Rows,[string]$Column) {
    $sum=0.0
    foreach($x in $Rows){$sum+=[Math]::Log(1+[double]::Parse($x.$Column,[cultureinfo]::InvariantCulture)/100)}
    [Math]::Round(100*([Math]::Exp($sum/$Rows.Count)-1),3)
}
$cycles=Import-Csv "$Folder/Lifecycle.csv"
$summary=foreach($group in $cycles | Group-Object size,policy){
    $cells=$group.Group
    if($cells.Count -ne 6){throw "Missing GC or runtime for $($group.Name)"}
    $row=[ordered]@{size=$cells[0].size;policy=$cells[0].policy}
    foreach($column in 'vsPrior','trackVsPrior','disposeVsPrior','vsDevelopment','trackVsDevelopment','disposeVsDevelopment'){
        $row[$column]=if($cells[0].$column){Get-Change $cells $column}else{''}
    }
    [pscustomobject]$row
}
$summary | Export-Csv "$Folder/LifecycleSummary.csv" -UseQuotes AsNeeded
$writers=Import-Csv "$Folder/Writers.csv"
$overlap=foreach($group in $writers | Group-Object policy){
    foreach($min in 1,8,16){
        $cells=@($group.Group|Where-Object {[int]$_.pairedRounds -ge $min})
        if(!$cells.Count){continue}
        [pscustomobject]@{policy=$group.Name;minRounds=$min;cells=$cells.Count;
            faster=@($cells|Where-Object {[double]$_.overlapVsPrior -lt 0}).Count
            allVsPrior=Get-Change $cells 'allVsPrior'
            overlapVsPrior=Get-Change $cells 'overlapVsPrior'}
    }
}
$overlap | Export-Csv "$Folder/OverlapPrior.csv" -UseQuotes AsNeeded
