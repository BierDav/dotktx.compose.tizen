package quay.data.download

class DownloadHttpException(val status: Int) : Exception("HTTP $status")
