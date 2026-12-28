SET NOCOUNT ON;

SELECT CAST(SERVERPROPERTY('ProductVersion') AS varchar(20))     AS version,
       CAST(SERVERPROPERTY('ProductUpdateLevel') AS varchar(10)) AS cu,
       CAST(SERVERPROPERTY('Edition') AS varchar(60))            AS edition;

-- Three-dimensional toy vectors: same direction, then right angle
SELECT VECTOR_DISTANCE('cosine', CAST('[1,0,0]' AS vector(3)), CAST('[5,0,0]' AS vector(3))) AS same_direction,
       VECTOR_DISTANCE('cosine', CAST('[1,0,0]' AS vector(3)), CAST('[0,1,0]' AS vector(3))) AS right_angle;
GO